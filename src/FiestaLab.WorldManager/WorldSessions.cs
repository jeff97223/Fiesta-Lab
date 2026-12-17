using System.Collections.Concurrent;
using System.Buffers.Binary;
using FiestaLibReloaded.Networking;
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLab.Login;

namespace FiestaLab.WorldManager;

// One trusted, serial owner. No network listener and no authentication fallback.
public sealed record ZoneReservation(int CharacterId, string CharacterName, int MapId, ushort WorldHandle, byte Slot);

public sealed class WorldSessions(WorldTransferStore transfers, AccountCharacterRoster roster, byte worldNumber,
    TimeProvider? timeProvider = null, ActionViewCatalog? actionViews = null)
{
    private readonly ConcurrentDictionary<long, Session> active = new();
    private readonly object sessionIndexGate=new();
    private ushort nextHandle = 7999;
    private readonly ConcurrentDictionary<int, ZoneEntityHandles> mapHandles = new();
    private ZoneEntityHandles HandlesFor(int mapId)=>mapHandles.GetOrAdd(mapId,_=>new ZoneEntityHandles());
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly ActionViewCatalog? actionViewCatalog=actionViews;
    private static readonly TimeSpan ZoneReservationLifetime = TimeSpan.FromSeconds(30);

    public Session? Open(ReadOnlySpan<byte> ticket, string accountName)
    {
        if (!transfers.TryRedeem(ticket, accountName, worldNumber, out var identity) || identity is null)
            return null;
        lock(sessionIndexGate)
        {
        if (active.ContainsKey(identity.AccountId) || active.Count >= 128) return null;
        do { nextHandle = nextHandle >= 9499 ? (ushort)8000 : (ushort)(nextHandle + 1); }
        while (active.Values.Any(s => s.Handle == nextHandle));
        var session = new Session(this, identity, nextHandle);
        if(!active.TryAdd(identity.AccountId,session))throw new InvalidOperationException("Duplicate session");
        return session;
        }
    }

    private bool IsActive(Session session) =>
        active.TryGetValue(session.AccountId, out var current) && ReferenceEquals(current, session);

    public sealed class Session
    {
        private readonly WorldSessions owner;
        internal WorldKqRefresh KqRefresh { get; private set; } = new();
        internal WorldCharacterOptions.SessionPreferences Preferences { get; } = new();
        internal bool ReturnedToLobby { get; private set; }
        private bool logoutReady;
        private CombatRoute? selectedRoute;
        private int selectedMapId;
        private CombatRoute? selected
        {
            get=>selectedRoute;
            set{selectedRoute=value;Volatile.Write(ref selectedMapId,value?.MapId??0);}
        }
        public int CurrentMapId=>Volatile.Read(ref selectedMapId);
        internal CombatRoute? CurrentRoute=>selected;
        internal bool CanObservePeer(CombatRoute route,int radius)=>IsZoneLoaded &&
            selected is {} viewer && viewer.MapId==route.MapId && playerSightProjection.HasPeer(route) &&
            CapturePlayerSight(radius).Any(p=>p.Route==route);
        private bool KnowsCombatHandle(CombatRoute source,ushort handle)
        {
            if(selected is not {} route||route.MapId!=source.MapId)return false;
            return handle==source.Identity.Handle||handle==route.Identity.Handle||
                owner.active.Values.Any(p=>p.WorldNumber==WorldNumber&&p.selected is {} peer&&peer.MapId==route.MapId&&
                    peer.Identity.Handle==handle&&p.IsZoneLoaded&&playerSightProjection.HasPeer(peer))||
                (owner.HandlesFor(route.MapId).ResolveMob(handle) is int id&&advertisedMobs.ContainsKey(id));
        }
        internal bool CanObserveCombatPacket(CombatRoute source,FiestaPacket packet)
        {
            if(selected is not {} route||route.MapId!=source.MapId)return false;
            var body=packet.Payload.Span;
            bool Known(ushort handle)=>KnowsCombatHandle(source,handle);
            return packet.Opcode switch
            {
                0x2447 or 0x2448 or 0x244A=>body.Length>=4&&Known(BinaryPrimitives.ReadUInt16LittleEndian(body))&&
                    Known(BinaryPrimitives.ReadUInt16LittleEndian(body[2..])),
                0x2452=>ZoneMagicSkillCodec.ProjectPeerDamageNa2016(packet,source.Identity.Handle,Known) is not null,
                0x2451=>body.Length==14&&BinaryPrimitives.ReadUInt16LittleEndian(body)==source.Identity.Handle,
                0x2457=>body.Length>=4&&Known(BinaryPrimitives.ReadUInt16LittleEndian(body[2..])),
                0x243D or 0x2438 or 0x2456=>body.Length>=2&&Known(BinaryPrimitives.ReadUInt16LittleEndian(body)),
                0x2069=>body.Length==22&&Known(BinaryPrimitives.ReadUInt16LittleEndian(body)),
                0x2021 or 0x2023 or 0x2025=>body.Length==(packet.Opcode==0x2021?3:packet.Opcode==0x2023?5:2)&&
                    BinaryPrimitives.ReadUInt16LittleEndian(body)==source.Identity.Handle,
                _=>false
            };
        }
        internal IReadOnlyList<FiestaPacket> ProjectPeerCombat(CombatRoute source,IReadOnlyList<FiestaPacket> packets)
        {
            var result=new List<FiestaPacket>();
            if(selected is not {} route||route.MapId!=source.MapId)return result.AsReadOnly();
            foreach(var packet in packets)
            {
                if(packet.Opcode==0x2452)
                {
                    var projected=ZoneMagicSkillCodec.ProjectPeerDamageNa2016(packet,source.Identity.Handle,h=>KnowsCombatHandle(source,h));
                    if(projected is not {} damage)continue;
                    result.Add(damage);
                    // Only the healed player gets the private HP confirmation.
                    var body=damage.Payload.Span;
                    if(body.Length==19&&body[4]==1&&
                        BinaryPrimitives.ReadUInt16LittleEndian(body[5..])==Handle&&(body[7]&0x10)!=0)
                        result.Add(ZoneMobMotionCodec.Health(checked((int)BinaryPrimitives.ReadUInt32LittleEndian(body[13..])),
                            BinaryPrimitives.ReadUInt16LittleEndian(body[17..])));
                    continue;
                }
                if(CanObserveCombatPacket(source,packet))
                {
                    if(packet.Opcode==0x2069)MarkForcedNotice(packet);
                    result.Add(packet);
                }
            }
            return result.AsReadOnly();
        }
        private CombatRoute? preparedLoad;
        private bool loadSent, loadCompleted;
        private ushort? selectedTarget;
        private readonly Dictionary<ushort, (long Id, bool CanLoot)> advertisedDrops = new();
        private sealed record PendingItemDrop(CombatRoute Route,CharacterItemCell Cell,int Quantity);
        private PendingItemDrop? pendingItemDrop;
        internal bool HasPendingItemDrop=>pendingItemDrop is not null;
        internal void CancelItemDrop()=>pendingItemDrop=null;
        private readonly Dictionary<int, VisibleMob> advertisedMobs = new();
        private readonly HashSet<int> movingMobs = new();
        // Compare the actual announced trajectory, not just the presence of
        // a forced state. A second displacement may replace the first.
        private readonly record struct ForcedNotice(PursuitPoint Origin,PursuitPoint Destination,ushort Speed,bool Backward)
        {
            public static ForcedNotice From(ReinforcedMovement plan)=>new(plan.Origin,plan.Destination,plan.Speed,plan.Backward);
        }
        private readonly Dictionary<int,ForcedNotice> forcedMobs=new();
        private void MarkForcedNotice(FiestaPacket packet)
        {
            var body=packet.Payload.Span;
            if(body.Length!=22)return;
            ushort handle=BinaryPrimitives.ReadUInt16LittleEndian(body);
            if(selected is {} route&&owner.HandlesFor(route.MapId).ResolveMob(handle) is int id&&advertisedMobs.ContainsKey(id))
            {
                var origin=new PursuitPoint(checked((int)BinaryPrimitives.ReadUInt32LittleEndian(body[2..])),checked((int)BinaryPrimitives.ReadUInt32LittleEndian(body[6..])));
                var end=new PursuitPoint(checked((int)BinaryPrimitives.ReadUInt32LittleEndian(body[10..])),checked((int)BinaryPrimitives.ReadUInt32LittleEndian(body[14..])));
                forcedMobs[id]=new(origin,end,BinaryPrimitives.ReadUInt16LittleEndian(body[18..]),(BinaryPrimitives.ReadUInt16LittleEndian(body[20..])&1)!=0);
                movingMobs.Remove(id);
            }
        }
        private void AppendForcedNotice(List<FiestaPacket> packets,ushort handle,ReinforcedMovement plan)
        {
            var notice=ZoneMobMotionCodec.Reinforced(handle,plan.Origin,plan);
            MarkForcedNotice(notice);
            packets.Add(ZoneMobMotionCodec.CancelSkill(handle));
            packets.Add(notice);
        }
        private readonly Dictionary<int, byte> mobSwingIndices = new();
        private ushort playerHpOrder;
        private AbnormalResourceBonus projectedResourceBonus;
        private bool deathMenuSent;
        private readonly ZoneOwnedCurseProjection curseProjection=new();
        private ZonePlayerSightProjection playerSightProjection=new();
        private int lastMobFrame = -1;
        private bool normalAttackActive;
        private ZoneObjectSkillRequest? pendingSkillRequest;
        private ZoneFieldSkillRequest? pendingFieldSkillRequest;
        internal SkillImpactObservation? LastSkillObservation {get;private set;}
        internal ushort DiagnosticSkillSequence=>skillSequence;
        internal bool HasDiagnosticPendingSkill=>HasPendingSkill;
        internal int DiagnosticSkillAvailability(ushort id)=>owner.Roster.SkillAvailability(id);
        private bool HasPendingSkill=>pendingSkillRequest.HasValue||pendingFieldSkillRequest.HasValue;
        private sealed record OpenMerchant(CombatRoute Route,NpcPlacement Npc,PursuitPoint Origin);
        private OpenMerchant? openMerchant;
        private sealed record PendingScroll(byte Slot,ushort ItemId,ushort? SkillId,long Due,bool RideFood=false);
        private PendingScroll? pendingScroll;
        private long nextScrollUseTick;
        private sealed record ReservedStone(CombatRoute Route,long Due);
        private ReservedStone? reservedHpStone,reservedSpStone;
        private byte stance = 1;
        private byte attackSequence, damageIndex;
        private ushort skillSequence;
        private ZoneReservation? pending;
        private OwnedCharacter? tutorialQuestion;
        private long preparedAt;
        internal Session(WorldSessions owner, WorldTransferIdentity identity, ushort handle)
        {
            this.owner = owner;
            DiagnosticSessionId=identity.DiagnosticSessionId??Guid.NewGuid();
            AccountId = identity.AccountId;
            WorldNumber = identity.WorldNumber;
            Handle = handle;
        }
        public Guid DiagnosticSessionId {get;}
        public long AccountId { get; }
        public byte WorldNumber { get; }
        public ushort Handle { get; }

        public IReadOnlyList<OwnedCharacter> ListCharacters() =>
            owner.IsActive(this) ? owner.Roster.List(AccountId, WorldNumber) : Array.Empty<OwnedCharacter>();

        public FiestaLibReloaded.Networking.FiestaPacket BuildCharacterList(
            Func<OwnedCharacter, AvatarPresentation?> resolve)
        {
            if (!owner.IsActive(this) || selected.HasValue)
                throw new InvalidOperationException("Character list requires an active selection session.");
            return CharacterListCodec.Encode(Handle, ListCharacters(), character =>
            {
                var presentation = resolve(character);
                var appearance = character.Appearance;
                if (presentation is null || appearance is null) return presentation;
                return presentation with
                {
                    Gender = appearance.Gender, Class = appearance.Class, Race = appearance.Race,
                    Hair = appearance.Hair, HairColor = appearance.HairColor, Face = appearance.Face,
                    TutorialState = character.TutorialState ?? presentation.TutorialState,
                    TutorialStep = character.TutorialState.HasValue ? (byte)0 : presentation.TutorialStep,
                    LoginMap = character.TutorialState == 0 ? "RouT" : presentation.LoginMap
                };
            });
        }

        // Only trusted server code may call this with a validated creation plan.
        // Client requests must first pass game-data eligibility and appearance checks.
        public Outcome CreateCharacter(byte slot, int characterId, string name, int mapId,
            PursuitPoint position, int maxHp, CharacterAppearance appearance)
        {
            if (!owner.IsActive(this) || selected.HasValue || appearance is null || !appearance.IsValid())
                return Outcome.Invalid;
            return owner.Roster.Create(AccountId, WorldNumber, slot, characterId, name,
                mapId, position, maxHp, appearance);
        }

        // P1 supports ordinary level-one creation; advanced starting levels/XP
        // require an explicit eligibility policy and a richer initial snapshot.
        // Appearance must already have been validated against trusted game data.
        public Outcome CreateBasicCharacter(byte slot, int characterId, string name,
            CharacterAppearance appearance, CharacterStarterCatalog catalog,
            Func<string, int?> resolveMap)
        {
            if (!owner.IsActive(this) || selected.HasValue || appearance is null || !appearance.IsValid())
                return Outcome.Invalid;
            var start = catalog.Defaults.Find(appearance.Class);
            var kit = catalog.Find(appearance.Class);
            if (start is null || kit is null || start.Level != 1 || start.Experience != 0)
                return Outcome.Invalid;
            var mapId = resolveMap(start.Map);
            if (mapId is null) return Outcome.Invalid;
            return owner.Roster.Create(AccountId, WorldNumber, slot, characterId, name, mapId.Value,
                new PursuitPoint(start.X, start.Y), start.Hp, appearance, kit, tutorialState: 0);
        }

        // In-process reservation, not the client's wire credential. The network adapter
        // must independently establish the Zone peer and verify the actual client data checks.
        public ZoneReservation? PrepareZoneEntry(byte slot)
        {
            if (!owner.IsActive(this) || selected.HasValue || slot > 5) return null;
            pending = null;
            tutorialQuestion = null;
            var character = ListCharacters().SingleOrDefault(c => c.Slot == slot);
            var snapshot = owner.Roster.SavedCharacter(AccountId, WorldNumber, slot);
            if (character is null || snapshot is null || snapshot.CharacterId != character.CharacterId)
                return null;
            preparedAt = owner.clock.GetTimestamp();
            pending = new ZoneReservation(character.CharacterId, character.Name, snapshot.MapId, Handle, slot);
            return pending;
        }

        internal void CancelZoneEntry(ZoneReservation reservation)
        {
            if (ReferenceEquals(pending, reservation)) pending = null;
        }

        // A zero error for selection means a tutorial question, not admission.
        internal ZoneReservation? PrepareWireZoneEntry(byte slot,
            Func<OwnedCharacter, AvatarPresentation?> resolve, out ushort error)
        {
            error = 0x145;
            if (!owner.IsActive(this) || selected.HasValue) return null;
            tutorialQuestion = null;
            if (slot > 5) { error = 0x143; return null; }
            pending = null;
            var character = ListCharacters().SingleOrDefault(c => c.Slot == slot);
            if (character is null) { error = 0x31EB; return null; }
            if (character.TutorialState == 0)
            {
                tutorialQuestion = character;
                error = 0;
                return null;
            }
            if ((character.TutorialState ?? resolve(character)?.TutorialState) != 2) return null;
            return PrepareZoneEntry(slot);
        }

        // A zero error here means an unsolicited/stale answer: no response.
        internal ZoneReservation? AnswerWireTutorial(byte answer, out ushort error)
        {
            error = 0;
            var question = tutorialQuestion;
            tutorialQuestion = null;
            if (!owner.IsActive(this) || selected.HasValue || question is null) return null;
            error = 0x145;
            if (answer != 1) return null;
            if (owner.Roster.SkipTutorial(AccountId, WorldNumber, question.Slot, question.CharacterId) != Outcome.Ok)
                return null;
            return PrepareZoneEntry(question.Slot);
        }

        internal void CancelWireTutorial() => tutorialQuestion = null;

        // Trusted server boundary only: call after successful network-level admission.
        // Object identity, not client-supplied fields, establishes this internal reservation.
        public Outcome RedeemZoneEntry(ZoneReservation reservation, int destinationMapId, out CombatRoute? route)
        {
            route = null;
            if (!owner.IsActive(this) || selected.HasValue || pending is null ||
                !ReferenceEquals(pending, reservation) || pending.MapId != destinationMapId)
                return Outcome.Invalid;
            var entry = pending;
            pending = null;
            if (owner.clock.GetElapsedTime(preparedAt) >= ZoneReservationLifetime)
                return Outcome.Invalid;
            var snapshot = owner.Roster.SavedCharacter(AccountId, WorldNumber, entry.Slot);
            if (snapshot is null || snapshot.CharacterId != entry.CharacterId || snapshot.MapId != entry.MapId)
                return Outcome.Invalid;
            return Select(entry.Slot, out route);
        }

        // Internal boundary: the host must already have established the authorized Zone peer
        // and obtained this exact reservation from the authenticated World session.
        // A matching checksum report alone never grants admission.
        public Outcome AdmitZoneEntry(ZoneReservation reservation,
            FiestaLibReloaded.Networking.FiestaPacket packet, ZoneDataIntegrity integrity,
            int destinationMapId, out CombatRoute? route)
        {
            route = null;
            if (reservation is null || integrity is null ||
                !ZoneEntryCodec.TryReadMapLogin(packet, out var request) || request is null ||
                request.WorldHandle != reservation.WorldHandle ||
                !string.Equals(request.CharacterName, reservation.CharacterName, StringComparison.Ordinal) ||
                !integrity.Matches(request))
                return Outcome.Invalid;
            return RedeemZoneEntry(reservation, destinationMapId, out route);
        }

        // Server-controlled map name resolver; no client-supplied state.
        public IReadOnlyList<FiestaLibReloaded.Networking.FiestaPacket> BuildInitialZonePackets(
            Func<int, string?> resolveMap)
        {
            if (!owner.IsActive(this) || selected is not CombatRoute route)
                throw new InvalidOperationException("Zone character is not selected");
            var character = ListCharacters().SingleOrDefault(c => c.CharacterId == route.CharacterId);
            var state = owner.Roster.CaptureOwned(AccountId, WorldNumber, route);
            string? mapName = resolveMap(route.MapId);
            if (character is null || state is null || mapName is null)
                throw new InvalidDataException("Missing authoritative Zone character state");
            return ZoneCharacterCodec.EncodeInitial(character, state.Value, mapName);
        }

        public IReadOnlyList<FiestaLibReloaded.Networking.FiestaPacket> BuildInitialSkillPackets(
            StarterSkillCatalog catalog)
        {
            if (!owner.IsActive(this) || selected is not CombatRoute route || preparedLoad.HasValue)
                throw new InvalidOperationException("Initial skill projection requires the loading character");
            var character = ListCharacters().SingleOrDefault(c => c.CharacterId == route.CharacterId);
            var state = owner.Roster.CaptureOwned(AccountId, WorldNumber, route);
            if (character is null || state is null)
                throw new InvalidDataException("Missing authoritative skill state");
            return ZoneStarterSkillsCodec.Encode(character, state.Value, catalog);
        }

        public IReadOnlyList<FiestaLibReloaded.Networking.FiestaPacket> BuildInitialInventoryPackets(
            Func<InitialItemCell, byte[]?> attributes)
        {
            if (!owner.IsActive(this) || selected is not CombatRoute route || preparedLoad.HasValue)
                throw new InvalidOperationException("Initial inventory requires the loading character");
            var character = ListCharacters().SingleOrDefault(c => c.CharacterId == route.CharacterId);
            var state = owner.Roster.CaptureOwned(AccountId, WorldNumber, route);
            if (character is null || state is null)
                throw new InvalidDataException("Missing authoritative inventory state");
            var inventory = owner.Roster.CaptureOwnedInventory(AccountId, WorldNumber, route)
                ?? throw new InvalidDataException("Missing authoritative inventory");
            return ZoneStarterInventoryCodec.Encode(character, state.Value, inventory, attributes);
        }

        internal OwnedCharacter? SelectedCharacter() =>
            owner.IsActive(this) && selected is CombatRoute route
                ? ListCharacters().SingleOrDefault(c => c.CharacterId == route.CharacterId)
                : null;

        internal bool CanBeginInitialLoad(CombatRoute route) =>
            owner.IsActive(this) && selected == route && !preparedLoad.HasValue &&
            owner.Roster.CaptureOwned(AccountId, WorldNumber, route) is not null;

        // A failed wire exchange must never leave gameplay enabled.
        // Retain the prepared route to prevent retry on the same admission.
        internal void InvalidateInitialLoad(CombatRoute route)
        {
            if (!owner.IsActive(this) || selected != route || preparedLoad != route) return;
            loadSent = false;
            loadCompleted = false;
            selectedTarget = null;
            normalAttackActive = false;
        }

        // Assemble the initial level-one entry burst before notifying the host.
        // No packets are sent here; attribute providers must be trusted and validated.
        public IReadOnlyList<FiestaPacket> PrepareInitialZoneBurst(
            Func<int, string?> resolveMap, StarterSkillCatalog catalog,
            Func<InitialItemCell, byte[]?> attributes)
        {
            if (!owner.IsActive(this) || selected is not CombatRoute route || preparedLoad.HasValue)
                throw new InvalidOperationException("No new initial Zone burst to prepare");
            var character = ListCharacters().SingleOrDefault(c => c.CharacterId == route.CharacterId);
            var state = owner.Roster.CaptureOwnedParameters(AccountId, WorldNumber, route);
            string? mapName = resolveMap(route.MapId);
            if (character is null || state is null || mapName is null)
                throw new InvalidDataException("Missing authoritative initial Zone state");

            // Encode from one captured state; failure leaves the load unprepared.
            var packets = new List<FiestaPacket>();
            packets.AddRange(ZoneCharacterCodec.EncodeInitial(character, state.Value, mapName));
            byte[] EmptyQuest(int length)
            {
                var body = new byte[length];
                BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)character.CharacterId);
                return body;
            }
            // Fresh P1 characters only: no quests, titles, buffs or group membership.
            var doing = EmptyQuest(6);
            doing[4] = 1;
            var done = EmptyQuest(12);
            BinaryPrimitives.WriteUInt16LittleEndian(done.AsSpan(6), 12);
            packets.Add(new FiestaPacket(0x103A, doing));
            packets.Add(new FiestaPacket(0x103B, done));
            packets.Add(new FiestaPacket(0x10CE, EmptyQuest(6)));
            packets.Add(new FiestaPacket(0x10D7, EmptyQuest(6)));
            packets.AddRange(ZoneStarterSkillsCodec.Encode(character, state.Value, catalog));
            var inventory = owner.Roster.CaptureOwnedInventory(AccountId, WorldNumber, route)
                ?? throw new InvalidDataException("Missing authoritative inventory");
            packets.AddRange(ZoneStarterInventoryCodec.Encode(character, state.Value, inventory, attributes));
            packets.Add(new FiestaPacket(0x1049, new byte[6]));
            packets.Add(new FiestaPacket(0x104A, new byte[2]));
            packets.Add(new FiestaPacket(0x1048, new byte[] { 255, 255, 255, 255 }));
            // Coin exchange and periodic quests are not enabled in P1.
            packets.Add(new FiestaPacket(0x10DE, new byte[16]));
            packets.Add(new FiestaPacket(0x441E, new byte[16]));
            packets.Add(ZoneMapLoadCodec.EncodeAck(character, state.Value));
            preparedLoad = route;
            return packets.AsReadOnly();
        }

        public bool IsZoneLoaded => owner.IsActive(this) && loadCompleted &&
            selected.HasValue && preparedLoad == selected &&
            owner.Roster.CaptureOwned(AccountId, WorldNumber, selected.Value) is not null;

        // Prepare the final packet separately: intermediate entry packets must still
        // be transmitted by the future host before this acknowledgement.
        public FiestaLibReloaded.Networking.FiestaPacket PrepareZoneLoadAck()
        {
            if (!owner.IsActive(this) || selected is not CombatRoute route || preparedLoad.HasValue)
                throw new InvalidOperationException("No new map load to acknowledge");
            var character = ListCharacters().SingleOrDefault(c => c.CharacterId == route.CharacterId);
            var state = owner.Roster.CaptureOwnedParameters(AccountId, WorldNumber, route);
            if (character is null || state is null)
                throw new InvalidDataException("Missing authoritative map load state");
            var packet = ZoneMapLoadCodec.EncodeAck(character, state.Value);
            preparedLoad = route;
            return packet;
        }

        // Trusted host notification only after the complete entry burst was sent.
        public bool MarkZoneLoadSent(CombatRoute route)
        {
            if (!owner.IsActive(this) || selected != route || preparedLoad != route ||
                loadSent || owner.Roster.CaptureOwned(AccountId, WorldNumber, route) is null)
                return false;
            loadSent = true;
            return true;
        }

        // Legacy internal caller; the future transport must use the overload and send
        // the refresh at the end of the post-load sequence.
        public bool CompleteZoneLoad(FiestaPacket packet) => CompleteZoneLoad(packet, out _);

        public bool CompleteZoneLoad(FiestaPacket packet, out IReadOnlyList<FiestaPacket> refresh)
            => CompleteZoneLoad(packet, out _, out refresh);

        // Separate batches: equipment before sight exchange, parameters at the end.
        public bool CompleteZoneLoad(FiestaPacket packet, out IReadOnlyList<FiestaPacket> equipment,
            out IReadOnlyList<FiestaPacket> refresh)
            => CompleteZoneLoad(packet, out equipment, out _, out refresh);

        private CharacterMovementSpeed? projectedMovementSpeed;

        // Movement speed follows sight exchange and precedes the final parameter refresh.
        public bool CompleteZoneLoad(FiestaPacket packet, out IReadOnlyList<FiestaPacket> equipment,
            out IReadOnlyList<FiestaPacket> movement, out IReadOnlyList<FiestaPacket> refresh)
        {
            movement = Array.Empty<FiestaPacket>();
            equipment = Array.Empty<FiestaPacket>();
            refresh = Array.Empty<FiestaPacket>();
            if (!owner.IsActive(this) || !loadSent || loadCompleted ||
                selected is not CombatRoute route || preparedLoad != route ||
                !ZoneMapLoadCodec.IsLoadComplete(packet))
                return false;
            var character = ListCharacters().SingleOrDefault(c => c.CharacterId == route.CharacterId);
            var state = owner.Roster.CaptureOwnedParameters(AccountId, WorldNumber, route);
            if (character is null || state is null) return false;
            try
            {
                var inventory = owner.Roster.CaptureOwnedInventory(AccountId, WorldNumber, route)
                    ?? throw new InvalidDataException("Missing authoritative equipment");
                var initialEquipment = ZoneMapLoadCodec.EncodeInitialEquipment(character,state.Value,inventory,owner.Roster.EquipmentCatalog);
                var initialRefresh = ZoneMapLoadCodec.EncodeInitialRefresh(character, state.Value);
                var speed=owner.Roster.OwnedMovementSpeed(AccountId,WorldNumber,route)
                    ??throw new InvalidDataException("Missing authoritative movement speed");
                var initialMovement = Array.AsReadOnly(new[] { ZoneMapLoadCodec.EncodeInitialMovementSpeed(character,state.Value,speed) });
                projectedMovementSpeed=speed;
                equipment = initialEquipment;
                movement = initialMovement;
                refresh = initialRefresh;
            }
            catch (InvalidDataException) { return false; }
            projectedResourceBonus=state.Value.ResourceBonus;
            loadCompleted = true;
            return true;
        }

        // Read authoritative state after completed admission or a serial gameplay tick.
        public IReadOnlyList<FiestaPacket> SyncOwnedCurse(bool initial=false)
        {
            if(!IsZoneLoaded || selected is not CombatRoute route ||
                owner.Roster.CaptureOwned(AccountId,WorldNumber,route) is not {} state)
                return Array.Empty<FiestaPacket>();
            var packets=state.AbnormalStates is {} states?curseProjection.SyncStates(route,states,state.StateClock,initial):curseProjection.Sync(route,state.TbCurse,state.TbCurseRemainingTicks,initial);
            bool resourceChanged=state.ResourceBonus!=projectedResourceBonus;
            projectedResourceBonus=state.ResourceBonus;
            // A resource delta may occur without a wire-visible state change.
            if(initial || (packets.Count==0&&!resourceChanged)) return packets;
            var parameters=owner.Roster.CaptureOwnedParameters(AccountId,WorldNumber,route)
                ?? throw new InvalidDataException("Missing authoritative curse parameters");
            if(parameters.EquipmentParameters is null || parameters.ClassStats is null)
                throw new InvalidDataException("Missing equipment or class data for curse projection");
            var character=ListCharacters().Single(c=>c.CharacterId==route.CharacterId);
            var result=packets.Append(ZoneMapLoadCodec.EncodeParameterRefresh(character,parameters)).ToList();
            if(resourceChanged)
            {
                playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                result.Add(ZoneMobMotionCodec.Health(parameters.State.Hp,playerHpOrder));
                if(parameters.Spirit is {} sp)result.Add(ZoneMagicSkillCodec.EncodeSpirit((uint)sp.Current));
            }
            return result.AsReadOnly();
        }

        // Serial owner only. Only completed, same-world/map sessions within the
        // existing sight radius are candidates; never expose lobby or pending routes.
        public IReadOnlyList<FiestaPacket> SyncPlayerSight(int radius)
        {
            if(!IsZoneLoaded || selected is not CombatRoute route) return Array.Empty<FiestaPacket>();
            return playerSightProjection.Sync(route,CapturePlayerSight(radius),owner.Roster.EquipmentCatalog);
        }

        internal IReadOnlyList<PlayerSightCandidate> CapturePlayerSight(int radius)
        {
            if(radius is <1 or >1_000_000) throw new ArgumentOutOfRangeException(nameof(radius));
            if(!IsZoneLoaded || selected is not CombatRoute route ||
                owner.Roster.CaptureOwned(AccountId,WorldNumber,route) is not {} viewer)
                return Array.Empty<PlayerSightCandidate>();
            var result=new List<PlayerSightCandidate>();
            long radiusSquared=(long)radius*radius;
            foreach(var peer in owner.active.Values)
            {
                if(ReferenceEquals(peer,this) || peer.WorldNumber!=WorldNumber || peer.CurrentMapId!=route.MapId ||
                    peer.selected is not CombatRoute other || other.MapId!=route.MapId || !peer.IsZoneLoaded ||
                    owner.Roster.CaptureOwned(peer.AccountId,peer.WorldNumber,other) is not {} state ||
                    state.State.Hp<=0 || peer.SelectedCharacter() is not {} character ||
                    character.Appearance is null) continue;
                long dx=(long)viewer.Position.X-state.Position.X,dy=(long)viewer.Position.Y-state.Position.Y;
                if(dx*dx+dy*dy>radiusSquared) continue;
                if(owner.Roster.CaptureOwnedInventory(peer.AccountId,peer.WorldNumber,other) is not {} inventory)
                    continue;
                // Plain P1 standing projection: facing is not yet persisted by
                // the existing movement owner; do not infer a client direction.
                result.Add(new(other,ZonePlayerSightCodec.EncodeRecord(character,state,inventory,peer.stance,0,owner.Roster.EquipmentCatalog),
                    state.TbCurse,state.TbCurseRemainingTicks){States=state.AbnormalStates,StateClock=state.StateClock,
                    ForcedMotion=state.ForcedMotion,ForcedRevision=state.ForcedRevision,
                    Motion=state.ForcedMotion is null&&
                        !owner.Roster.OwnedMovementRestricted(peer.AccountId,peer.WorldNumber,other)&&
                        peer.MovementIntent is {} motion&&motion.Goal!=state.Position?motion:null});
            }
            return result.AsReadOnly();
        }

        // Trusted Zone host only: initial sight exchange after accepted client completion.
        // Host owns radius and stable handle allocation, not the incoming packet.
        public IReadOnlyList<FiestaPacket> BuildInitialMobSight(int radius, Func<int, ushort?> resolveHandle)
        {
            if (!IsZoneLoaded || selected is not CombatRoute route)
                throw new InvalidOperationException("Zone load is not complete");
            var mobs = owner.Roster.CaptureOwnedVisibleMobs(AccountId, WorldNumber, route, radius)
                ?? throw new InvalidDataException("Missing owned map state");
            return ZoneSightCodec.EncodeMobs(mobs, route.Identity.Handle, resolveHandle);
        }

        // Host supplies the authoritative runtime map-name binding and both handle namespaces.
        public IReadOnlyList<FiestaPacket> BuildInitialSight(int radius, Func<int,string?> resolveMap,
            NpcPortalCatalog catalog, MobCatalog definitions,
            Func<int,ushort?> resolveMobHandle, Func<int,ushort?> resolveNpcHandle)
        {
            if (!IsZoneLoaded || selected is not CombatRoute route)
                throw new InvalidOperationException("Zone load is not complete");
            string mapName = resolveMap(route.MapId) ?? throw new InvalidDataException("Missing map binding");
            var mobs = owner.Roster.CaptureOwnedVisibleMobs(AccountId, WorldNumber, route, radius)
                ?? throw new InvalidDataException("Missing owned map state");
            return ZoneSightCodec.Encode(mobs, route.Identity.Handle, resolveMobHandle,
                mapName, catalog, definitions, resolveNpcHandle);
        }

        // P1 host path: one stable registry shared by all viewers of the same map.
        public IReadOnlyList<FiestaPacket> BuildInitialSight(int radius, Func<int,string?> resolveMap,
            NpcPortalCatalog catalog, MobCatalog definitions, Action<string>? diagnostic = null)
        {
            if (!IsZoneLoaded || selected is not CombatRoute route)
                throw new InvalidOperationException("Zone load is not complete");
            var handles = owner.HandlesFor(route.MapId);
            var packets = BuildInitialSight(radius, resolveMap, catalog, definitions, handles.Mob, handles.Npc);
            var mobs = owner.Roster.CaptureOwnedVisibleMobs(AccountId, WorldNumber, route, radius)
                ?? throw new InvalidDataException("Missing owned map state");
            advertisedMobs.Clear();
            foreach (var mob in mobs) advertisedMobs.Add(mob.RuntimeId,mob);
            movingMobs.Clear();
            forcedMobs.Clear();
            mobSwingIndices.Clear();
            lastMobFrame = -1;
            if (diagnostic is not null && ZonePosition() is PursuitPoint origin &&
                resolveMap(route.MapId) is string mapName)
                ZoneSightDiagnostics.Report(mapName, origin, radius, catalog, packets, handles.ResolveNpc, diagnostic);
            if(!mobs.Any(m=>m.ForcedMotion.HasValue||m.Travel.HasValue))return packets;
            var withMotion=packets.ToList();
            foreach(var mob in mobs)
                AppendMobTravel(withMotion,mob,handles.Mob(mob.RuntimeId));
            return withMotion.AsReadOnly();
        }

        private void AppendMobTravel(List<FiestaPacket> packets,VisibleMob mob,ushort? wireHandle)
        {
            if(wireHandle is not ushort handle)return;
            if(mob.ForcedMotion is {} forced)
            {
                packets.Add(ZoneMobMotionCodec.Reinforced(handle,mob.Position,forced));
                forcedMobs[mob.RuntimeId]=ForcedNotice.From(forced);movingMobs.Remove(mob.RuntimeId);
            }
            else if(mob.Travel is {} travel)
            {
                packets.Add(ZoneMobMotionCodec.Move(handle,mob.Position,travel.Destination,travel.Running,travel.Speed));
                movingMobs.Add(mob.RuntimeId);
            }
        }

        // Differential view. Initial sight was already sent by ZoneInitialTransport.
        // No new AI decisions are made here. Re-entering/respawned mobs get a fresh brief record.
        public IReadOnlyList<FiestaPacket> SyncMobSight(int radius, MapCombatTick? frame = null,
            ushort mobSwingSpeedMs = 500)
        {
            if (!IsZoneLoaded || selected is not CombatRoute route)
                return Array.Empty<FiestaPacket>();
            if (frame is not null && (frame.MapId != route.MapId || frame.TimeTenths <= lastMobFrame))
                return Array.Empty<FiestaPacket>();
            var current = owner.Roster.CaptureOwnedVisibleMobs(AccountId, WorldNumber, route, radius);
            if (current is null) return Array.Empty<FiestaPacket>();
            var handles = owner.HandlesFor(route.MapId);
            var next = current.ToDictionary(m=>m.RuntimeId);
            int currentHp=owner.Roster.CaptureOwned(AccountId,WorldNumber,route)?.State.Hp ?? 0;
            // Do not erase the world simply because this viewer died.
            if(currentHp==0)
                foreach(var pair in advertisedMobs) next.TryAdd(pair.Key,pair.Value);
            var packets = new List<FiestaPacket>();
            var removals = new List<(int Id,ushort Handle)>();
            var respawned = currentHp>0 ? frame?.RespawnedMobIds.ToHashSet() ?? new HashSet<int>() : new HashSet<int>();
            // Remove stale handles before reusing them for a fresh incarnation.
            foreach (var old in advertisedMobs.Values)
                if ((!next.ContainsKey(old.RuntimeId) || respawned.Contains(old.RuntimeId)) &&
                    handles.Mob(old.RuntimeId) is ushort handle)
                {
                    removals.Add((old.RuntimeId,handle));
                    // A stable wire handle can refer to a new incarnation.
                    // It must not preserve a previous selection/auto-attack.
                    if(selectedTarget==handle)
                    {
                        selectedTarget=null;
                        normalAttackActive=false;
                    }
                    if(respawned.Contains(old.RuntimeId))
                    {
                        packets.Add(ZoneLootCodec.Remove(handle));
                        movingMobs.Remove(old.RuntimeId);
                        forcedMobs.Remove(old.RuntimeId);
                        mobSwingIndices.Remove(old.RuntimeId);
                    }
                }
            var additions = current.Where(m=>!advertisedMobs.ContainsKey(m.RuntimeId) ||
                respawned.Contains(m.RuntimeId)).ToArray();
            packets.AddRange(ZoneSightCodec.EncodeMobs(additions,route.Identity.Handle,handles.Mob));
            foreach(var mob in additions)
                AppendMobTravel(packets,mob,handles.Mob(mob.RuntimeId));
            var motion = frame?.Mobs.ToDictionary(m=>m.MobId);
            foreach (var mob in current)
            {
                if (!advertisedMobs.TryGetValue(mob.RuntimeId,out var old) || respawned.Contains(mob.RuntimeId) ||
                    handles.Mob(mob.RuntimeId) is not ushort handle) continue;
                var priorStates=old.States.ToDictionary(x=>x.StateIndex);
                var currentStates=mob.States.ToDictionary(x=>x.StateIndex);
                foreach(var prior in old.States)
                    if(!currentStates.ContainsKey(prior.StateIndex))
                        packets.Add(ZoneAbnormalStateCodec.Reset(handle,prior.StateIndex));
                foreach(var state in mob.States)
                    if(!priorStates.TryGetValue(state.StateIndex,out var previous)||previous!=state)
                    {
                        packets.Add(ZoneAbnormalStateCodec.Set(handle,state.StateIndex));
                        packets.Add(ZoneAbnormalStateCodec.Brief(handle,state.StateIndex,
                            ZoneAbnormalStateCodec.RemainingMilliseconds(state.ExpiresAt-mob.StateClock),state.Strength));
                    }
                // A forced trajectory already announced at impact is not
                // overwritten by ordinary 2018/201A incremental movement.
                if(mob.ForcedMotion is {} forced)
                {
                    var notice=ForcedNotice.From(forced);
                    if(!forcedMobs.TryGetValue(mob.RuntimeId,out var previousNotice)||previousNotice!=notice)
                    {
                        packets.Add(ZoneMobMotionCodec.Reinforced(handle,mob.Position,forced));
                        forcedMobs[mob.RuntimeId]=notice;
                    }
                    movingMobs.Remove(mob.RuntimeId);
                    continue;
                }
                if(forcedMobs.Remove(mob.RuntimeId))
                {
                    packets.Add(ZoneMobMotionCodec.Stop(handle,mob.Position));
                    if(!mob.UsesNativeTravel||mob.Travel is null)continue;
                }
                if(mob.UsesNativeTravel)
                {
                    if(mob.Travel is {} travel)
                    {
                        if(!movingMobs.Contains(mob.RuntimeId)||old.Travel!=travel)
                            AppendMobTravel(packets,mob,handle);
                    }
                    else if(movingMobs.Remove(mob.RuntimeId)||old.Position!=mob.Position)
                        packets.Add(ZoneMobMotionCodec.Stop(handle,mob.Position));
                    continue;
                }
                if (old.Position != mob.Position)
                {
                    bool running = motion is not null && motion.TryGetValue(mob.RuntimeId,out var entry) &&
                        entry.Result.Motion.Decision.Action is PursuitAction.RunToward or PursuitAction.ReturnHome;
                    packets.Add(ZoneMobMotionCodec.Move(handle,old.Position,mob.Position,running));
                    movingMobs.Add(mob.RuntimeId);
                }
                else if (frame is not null && movingMobs.Remove(mob.RuntimeId))
                    packets.Add(ZoneMobMotionCodec.Stop(handle,mob.Position));
            }
            if (frame is not null)
            {
                lastMobFrame=frame.TimeTenths;
                // Each viewer projects the same resolved map pulse. Do not
                // broadcast again via the caster or replay old frames.
                foreach(var dot in frame.PeriodicHits)
                {
                    bool visibleDot=advertisedMobs.ContainsKey(dot.MobId)&&(next.ContainsKey(dot.MobId)||!dot.Health.Alive)&&!respawned.Contains(dot.MobId);
                    bool ownReward=dot.ExperienceAwarded>0&&dot.Caster==route.Identity;
                    if((!visibleDot&&!ownReward)||handles.Mob(dot.MobId) is not ushort dotHandle)continue;
                    if(ownReward)
                    {
                        var xp=new byte[6];
                        BinaryPrimitives.WriteUInt32LittleEndian(xp,(uint)dot.ExperienceAwarded);
                        BinaryPrimitives.WriteUInt16LittleEndian(xp.AsSpan(4),dotHandle);
                        packets.Add(new FiestaPacket(0x240B,xp));
                        if(dot.LevelUp)
                        {
                            var character=ListCharacters().Single(c=>c.CharacterId==route.CharacterId);
                            var parameters=owner.Roster.CaptureOwnedParameters(AccountId,WorldNumber,route)
                                ??throw new InvalidOperationException("Missing periodic level-up snapshot");
                            packets.Add(ZoneMapLoadCodec.EncodeLevelUp(character,parameters,dotHandle));
                            if(parameters.FreeRemaining is byte remain)packets.Add(new FiestaPacket(0x105B,new[]{remain}));
                        }
                    }
                    if(visibleDot)
                    {
                        packets.Add(ZoneAbnormalStateCodec.PeriodicDamage(dotHandle,dot.StateIndex,
                            dot.AppliedDamage,dot.Health.Hp,dot.HpOrder));
                        // Client 243C ignores zero remaining HP. Native so_mob_SendReallyKill
                        // sends 244A (defender, attacker); 0xFFFF is the unowned attacker.
                        if(!dot.Health.Alive)packets.Add(ZoneNormalAttackCodec.EncodeDeath(
                            dot.Caster.Handle==0?ushort.MaxValue:dot.Caster.Handle,dotHandle));
                    }
                }
                foreach(var dot in frame.PlayerPeriodicHits.Where(h=>h.Target==route.Identity))
                {
                    if(dot.AppliedDamage>0||dot.RecoveredHp>0)
                    {
                        playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                        packets.Add(dot.AppliedDamage>0
                            ?ZoneAbnormalStateCodec.PeriodicDamage(Handle,dot.StateIndex,dot.AppliedDamage,dot.Hp,playerHpOrder)
                            :ZoneAbnormalStateCodec.PeriodicHeal(Handle,dot.StateIndex,dot.Hp,playerHpOrder));
                    }
                    if(dot.RecoveredSp>0)packets.Add(ZoneMagicSkillCodec.EncodeSpirit((uint)dot.Sp));
                }
                // Reconstruct per-impact HP from final authoritative HP plus the remaining
                // applied damage in this ordered frame. Never apply damage a second time.
                var events = new List<(int MobId,MobStrikeOutcome Hit)>();
                foreach (var entry in frame.Mobs)
                {
                    if (entry.Result.Events.Count>0)
                    {
                        foreach (var ev in entry.Result.Events)
                            if (ev.Victim==route.Identity) events.Add((entry.MobId,ev));
                    }
                    else if (entry.Result.Victim==route.Identity && entry.Result.Event!=MobStrikeEvent.None)
                        events.Add((entry.MobId,new MobStrikeOutcome(entry.Result.Event,route.Identity,entry.Result.AppliedDamage)
                            {ShieldBlocked=entry.Result.ShieldBlocked}));
                }
                int hp=currentHp;
                long remaining=(long)hp+events.Where(e=>e.Hit.Event==MobStrikeEvent.Impact).Sum(e=>(long)e.Hit.AppliedDamage);
                foreach(var (id,hit) in events)
                {
                    if(hit.Event==MobStrikeEvent.Impact) remaining-=hit.AppliedDamage;
                    if(!advertisedMobs.ContainsKey(id) && !next.ContainsKey(id)) continue;
                    if(handles.Mob(id) is not ushort handle) continue;
                    byte index=mobSwingIndices.GetValueOrDefault(id);
                    if(hit.Event==MobStrikeEvent.Started || (hit.Event==MobStrikeEvent.Impact && index==0))
                    {
                        index=unchecked((byte)(index+1));
                        if(index==0) index=1;
                        mobSwingIndices[id]=index;
                        packets.Add(ZoneMobMotionCodec.Swing(handle,Handle,mobSwingSpeedMs,index));
                    }
                    if(hit.Event==MobStrikeEvent.Impact)
                    {
                        playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                        packets.Add(ZoneMobMotionCodec.Impact(handle,Handle,hit.AppliedDamage,
                            checked((int)remaining),playerHpOrder,index,hit.ShieldBlocked));
                    }
                    else if(hit.Event==MobStrikeEvent.Cancelled)
                        packets.Add(ZoneNormalAttackCodec.EncodeStop(handle));
                }
                if(events.Any(e=>e.Hit.Event==MobStrikeEvent.Impact))
                {
                    playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                    packets.Add(ZoneMobMotionCodec.Health(hp,playerHpOrder));
                    if(hp==0) normalAttackActive=false;
                }
            }
            foreach(var (id,handle) in removals)
                if(!respawned.Contains(id))
                {
                    packets.Add(ZoneLootCodec.Remove(handle));
                    movingMobs.Remove(id);
                    forcedMobs.Remove(id);
                    mobSwingIndices.Remove(id);
                }
            advertisedMobs.Clear();
            foreach(var pair in next) advertisedMobs.Add(pair.Key,pair.Value);
            return packets.AsReadOnly();
        }

        // A persisted dead character also gets the menu on reconnect.
        public IReadOnlyList<FiestaPacket> SyncDeathMenu()
        {
            if(!IsZoneLoaded || selected is not CombatRoute route || deathMenuSent ||
                owner.Roster.CaptureOwned(AccountId,WorldNumber,route)?.State.Hp!=0)
                return Array.Empty<FiestaPacket>();
            deathMenuSent=true;
            reservedHpStone=reservedSpStone=null;
            normalAttackActive=false;
            selectedTarget=null;
            stance=3;
            var body=new byte[9];
            BinaryPrimitives.WriteUInt32LittleEndian(body,180);
            body[4]=50;
            return new[] {new FiestaPacket(0x104D,body)};
        }

        // Client's request is empty. Destination, HP and route are server-owned.
        public bool TryHandleRevive(FiestaPacket packet,ZonePortalSettings settings,
            out ZonePortalTransition? transition)
        {
            transition=null;
            if(!IsZoneLoaded || selected is not CombatRoute route ||
               packet.Opcode!=0x104E || packet.Payload.Length!=0) return false;
            if(owner.Roster.CaptureOwned(AccountId,WorldNumber,route)?.State.Hp!=0) return true;
            if(settings.RevivePoint?.Invoke(route.MapId) is not { } target ||
                (target.MapId!=route.MapId && !settings.CanReloadOnCurrentZone(route.MapId,target.MapId)) ||
                target.Position.X<0 || target.Position.Y<0) return true;
            string? name=settings.ResolveMapName(target.MapId);
            var map=settings.Catalog.Maps.SingleOrDefault(m=>
                string.Equals(m.MapName,name,StringComparison.OrdinalIgnoreCase));
            if(map is null || map.Id is <0 or >ushort.MaxValue) return true;
            if(owner.Roster.ReviveOwned(AccountId,WorldNumber,route,target.MapId,target.Position,out var next)
                !=Outcome.Ok || next is not CombatRoute revived) return true;
            selected=revived;
            ResetZoneLoad();
            var body=new byte[10];
            BinaryPrimitives.WriteUInt16LittleEndian(body,(ushort)map.Id);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2),(uint)target.Position.X);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(6),(uint)target.Position.Y);
            transition=new(revived,new FiestaPacket(0x104F,body),false);
            return true;
        }

        // Resolve only currently living nearby monsters on the owned route.
        // This is a trusted host lookup, not yet an attack or a client packet handler.
        public int? ResolveVisibleMob(ushort handle, int radius)
        {
            if (!IsZoneLoaded || selected is not CombatRoute route) return null;
            int? id = owner.HandlesFor(route.MapId).ResolveMob(handle);
            if (id is null) return null;
            var mobs = owner.Roster.CaptureOwnedVisibleMobs(AccountId, WorldNumber, route, radius);
            return mobs is not null && mobs.Any(m => m.RuntimeId == id.Value) ? id : null;
        }

        // Host dispatch for an authenticated, loaded P1 Zone session.
        // Radius is server configuration, never a client-provided parameter.
        public bool TryHandleTargetRequest(FiestaPacket packet, int radius,
            out IReadOnlyList<FiestaPacket> reply)
        {
            reply = Array.Empty<FiestaPacket>();
            if (!IsZoneLoaded || selected is not CombatRoute route) return false;
            // Zone NA2016: NC_BAT_UNTARGET_REQ=8, empty body.
            if (packet.Opcode == 0x2408)
            {
                if (!packet.Payload.IsEmpty) return false;
                if (normalAttackActive)
                    reply = Array.AsReadOnly(new[] { ZoneNormalAttackCodec.EncodeStop(Handle) });
                selectedTarget = null;
                normalAttackActive = false;
                return true;
            }
            if (!ZoneTargetCodec.TryReadRequest(packet, out ushort handle)) return false;
            if (handle == ushort.MaxValue)
            {
                selectedTarget = null;
                normalAttackActive = false;
                reply = Array.AsReadOnly(new[] { ZoneTargetCodec.EncodeClear() });
                return true;
            }
            int? id = owner.HandlesFor(route.MapId).ResolveMob(handle);
            // Well-formed unresolved targets do not terminate the session.
            if (id is null) return true;
            var mobs = owner.Roster.CaptureOwnedVisibleMobs(AccountId, WorldNumber, route, radius);
            if (mobs is null) return true;
            var mob = mobs.FirstOrDefault(m => m.RuntimeId == id.Value);
            if (mob.RuntimeId == 0) return true;
            if(owner.Roster.ReserveOwnedTargetHpOrder(AccountId,WorldNumber,route,id.Value) is not ushort order)return true;
            FiestaPacket response;
            try { response = ZoneTargetCodec.EncodeMob(handle, mob, order); }
            catch (InvalidDataException) { return false; }
            if (selectedTarget != handle) normalAttackActive = false;
            selectedTarget = handle;
            reply = Array.AsReadOnly(new[] { response });
            return true;
        }

        // Only a loaded, owned character can supply a position or request an engine step.
        public PursuitPoint? ZonePosition() =>
            IsZoneLoaded && selected is CombatRoute route
                ? owner.Roster.CaptureOwned(AccountId, WorldNumber, route)?.Position : null;

        internal PeerMovementIntent? MovementIntent {get;set;}
        internal (long Revision,PlayerReinforcedMotion? Motion) ZoneForcedTravel=>IsZoneLoaded&&selected is {} route?
            owner.Roster.OwnedForcedTravel(AccountId,WorldNumber,route):default;
        internal PlayerReinforcedMotion? ZoneForcedMotion=>ZoneForcedTravel.Motion;
        internal IReadOnlyList<FiestaPacket> InterruptForForcedMotion()
        {
            var packets=new List<FiestaPacket>();
            if(normalAttackActive){normalAttackActive=false;packets.Add(ZoneNormalAttackCodec.EncodeStop(Handle));}
            pendingScroll=null;CancelItemDrop();CloseMerchant();
            MovementIntent=null;
            packets.AddRange(InterruptClassicRideCast());
            return packets;
        }
        internal bool ZoneAttackRestricted=>IsZoneLoaded&&selected is CombatRoute route&&
            owner.Roster.OwnedAttackRestricted(AccountId,WorldNumber,route);
        internal bool ZoneRunRestricted=>IsZoneLoaded&&selected is CombatRoute route&&
            owner.Roster.OwnedRunRestricted(AccountId,WorldNumber,route);
        internal bool ZoneMovementRestricted=>IsZoneLoaded&&selected is CombatRoute route&&
            owner.Roster.OwnedMovementRestricted(AccountId,WorldNumber,route);
        internal bool CanStopZoneAt(PursuitPoint reported)=>IsZoneLoaded&&selected is CombatRoute route&&
            owner.Roster.CanStopOwnedAt(AccountId,WorldNumber,route,reported);
        internal bool CanBeginZonePath(PursuitPoint goal)=>IsZoneLoaded&&selected is CombatRoute route&&
            owner.Roster.CanBeginOwnedPath(AccountId,WorldNumber,route,goal);

        internal bool SupportsTimedMovement=>IsZoneLoaded&&selected is CombatRoute route&&
            owner.Roster.SupportsOwnedTimedMovement(AccountId,WorldNumber,route);

        internal Outcome MoveZoneElapsed(PursuitPoint target,int elapsedMilliseconds,bool running)=>
            IsZoneLoaded&&selected is CombatRoute route
                ?owner.Roster.MoveOwnedElapsed(AccountId,WorldNumber,route,target,elapsedMilliseconds,running):Outcome.Missing;

        public CharacterMovementSpeed? ZoneMovementSpeed()=>
            IsZoneLoaded&&selected is CombatRoute route
                ?owner.Roster.OwnedMovementSpeed(AccountId,WorldNumber,route):null;

        internal FiestaPacket? ProjectMovementSpeed(CharacterMovementSpeed speed)
        {
            if(projectedMovementSpeed==speed)return null;
            projectedMovementSpeed=speed;
            return ZoneMapLoadCodec.EncodeMovementSpeed(speed);
        }

        public Outcome MoveZoneStep(PursuitPoint target) =>
            IsZoneLoaded && selected is CombatRoute route
                ? owner.Roster.MoveOwned(AccountId, WorldNumber, route, target) : Outcome.Missing;

        internal int? LoadedMapId => IsZoneLoaded ? selected?.MapId : null;

        internal int? ResolveZoneNpc(ushort handle) =>
            IsZoneLoaded && selected is CombatRoute route
                ? owner.HandlesFor(route.MapId).ResolveNpc(handle) : null;

        private static bool WithinMerchantRange(PursuitPoint a,PursuitPoint b)
        {
            long dx=(long)a.X-b.X,dy=(long)a.Y-b.Y;
            return dx*dx+dy*dy<=1_000_000;
        }

        public void CloseMerchant() => openMerchant=null;

        // Only a loaded character can open a merchant by a map-local NPC handle.
        // Native opening range is 1000; subsequent menu actions use the opening position.
        public bool TryOpenMerchant(FiestaPacket packet,ZonePortalSettings settings,
            out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded || selected is not CombatRoute route ||
                packet.Opcode!=0x200A || packet.Payload.Length!=2) return false;
            CloseMerchant();
            ushort handle=BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span);
            int? row=ResolveZoneNpc(handle);
            string? map=settings.ResolveMapName(route.MapId);
            var npc=settings.Catalog.Npcs.SingleOrDefault(n=>n.RowId==row &&
                string.Equals(n.Map,map,StringComparison.OrdinalIgnoreCase));
            if(npc is null) return false;
            bool stones=NpcMerchantCatalog.IsSoulStoneMerchant(npc);
            var opcode=NpcMerchantCatalog.TableMenuOpcode(npc);
            if(!stones && opcode is null) return false;
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            if(state is null || state.Value.State.Hp==0 || !state.Value.State.Eligible ||
                !WithinMerchantRange(state.Value.Position,npc.Position)) return true;
            FiestaPacket menu;
            if(stones)
            {
                if(state.Value.SoulStones is null || state.Value.ClassStats is not
                    {HpStone:{ } hp,SpStone:{ } sp}) return true;
                menu=ZoneSoulStoneCodec.Menu(hp,sp);
            }
            else
            {
                var offers=settings.Merchants?.Find(npc.MobName);
                if(offers is null || opcode is null) return true;
                menu=ZoneMerchantCodec.TableShop(opcode.Value,handle,offers);
            }
            openMerchant=new(route,npc,state.Value.Position);
            reply=new[]{menu};
            return true;
        }

        // Native soulstone purchase is independent of bag space and item tables.
        public bool TryHandleSoulStonePurchase(FiestaPacket packet,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded || selected is not CombatRoute route ||
                !ZoneSoulStoneCodec.TryReadPurchase(packet,out bool hp,out ushort count)) return false;
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            if(openMerchant is not { } menu || menu.Route!=route ||
                !NpcMerchantCatalog.IsSoulStoneMerchant(menu.Npc) || state is null ||
                state.Value.State.Hp==0 || !state.Value.State.Eligible ||
                !WithinMerchantRange(state.Value.Position,menu.Origin))
            {
                CloseMerchant();
                reply=new[]{ZoneSoulStoneCodec.PurchaseFailure(0x741)};return true;
            }
            ushort result=owner.Roster.PurchaseOwnedSoulStones(AccountId,WorldNumber,route,hp,count);
            if(result!=0){reply=new[]{ZoneSoulStoneCodec.PurchaseFailure(result)};return true;}
            var after=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            if(after is not {SoulStones:{ } stock,Money:long money})
                throw new InvalidOperationException("Soulstone purchase invariant broken");
            reply=new[]{ZoneMerchantCodec.Balance(money),ZoneSoulStoneCodec.PurchaseSuccess(hp,(ushort)(hp?stock.Hp:stock.Sp)),
                ZoneInventoryCodec.Ack(0x3004,0x201)};
            return true;
        }

        // Native HP/SP cooldowns are independent. The last 20 of 70 ticks
        // accept one reservation; early retries are silently ignored.
        public bool TryHandleSoulStoneUse(FiestaPacket packet,ZonePortalSettings? settings,int now,
            out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded || selected is not CombatRoute route ||
                !ZoneSoulStoneCodec.TryReadUse(packet,out bool hp)) return false;
            if(settings?.CanUseSoulStones?.Invoke(route.MapId)!=true)
            {reply=new[]{ZoneSoulStoneCodec.UseFailure()};return true;}
            var result=owner.Roster.CheckOwnedSoulStoneUse(AccountId,WorldNumber,route,hp,now,out long due);
            if(result==Outcome.Cooldown)
            {
                if(due-now<=SoulStoneCooldowns.ReservationWindow)
                {
                    if(hp) reservedHpStone=new(route,due);
                    else reservedSpStone=new(route,due);
                }
                return true;
            }
            if(hp) reservedHpStone=null; else reservedSpStone=null;
            reply=result==Outcome.Ok?CompleteSoulStoneUse(route,hp,now):new[]{ZoneSoulStoneCodec.UseFailure()};
            return true;
        }

        public IReadOnlyList<FiestaPacket> TickSoulStoneUse(ZonePortalSettings? settings,int now)
        {
            var packets=new List<FiestaPacket>();
            foreach(bool hp in new[]{true,false})
            {
                var reservation=hp?reservedHpStone:reservedSpStone;
                if(reservation is null || now<reservation.Due) continue;
                if(hp) reservedHpStone=null; else reservedSpStone=null;
                if(!IsZoneLoaded || selected!=reservation.Route ||
                    settings?.CanUseSoulStones?.Invoke(reservation.Route.MapId)!=true) continue;
                // Recheck actual living state and missing resource on execution.
                if(owner.Roster.CheckOwnedSoulStoneUse(AccountId,WorldNumber,reservation.Route,hp,now,out _)==Outcome.Ok)
                    packets.AddRange(CompleteSoulStoneUse(reservation.Route,hp,now));
            }
            return packets.AsReadOnly();
        }

        private IReadOnlyList<FiestaPacket> CompleteSoulStoneUse(CombatRoute route,bool hp,int now)
        {
            if(owner.Roster.UseOwnedSoulStone(AccountId,WorldNumber,route,hp,now)!=Outcome.Ok)
                return new[]{ZoneSoulStoneCodec.UseFailure()};
            var after=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            if(after is not {Spirit:{ } spirit} state)
                throw new InvalidOperationException("Soulstone recovery invariant broken");
            FiestaPacket resource;
            if(hp)
            {
                playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                resource=ZoneMobMotionCodec.Health(state.State.Hp,playerHpOrder);
            }
            else resource=ZoneMagicSkillCodec.EncodeSpirit((uint)spirit.Current);
            return new[]{ZoneSoulStoneCodec.SomeoneUse(hp,route.Identity.Handle),ZoneSoulStoneCodec.UseSuccess(hp),resource};
        }

        // Resolve prices and item identity from the server-owned catalogue.
        // Build projections before committing the atomic inventory/money snapshot.
        public bool TryHandleMerchantPurchase(FiestaPacket packet,ZonePortalSettings settings,
            ZoneInventorySettings inventorySettings,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded || selected is not CombatRoute route ||
                !ZoneMerchantCodec.TryReadPurchase(packet,out var itemId,out var lot)) return false;
            IReadOnlyList<FiestaPacket> Refuse(ushort code)=>new[]{ZoneInventoryCodec.Ack(0x3004,code)};
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            if(openMerchant is not { } menu || menu.Route!=route || state is null ||
                state.Value.State.Hp==0 || !state.Value.State.Eligible ||
                !WithinMerchantRange(state.Value.Position,menu.Origin))
            {
                CloseMerchant();
                reply=Refuse(0x204);return true;
            }
            if(!NpcMerchantCatalog.IsOrdinaryTradeMerchant(menu.Npc) || settings.Merchants?.Offers(menu.Npc.MobName,itemId)!=true ||
                inventorySettings.Catalog is not { } catalog ||
                catalog.Find(itemId) is not { } item || !PlainMerchantItem.CanBuy(item,lot) ||
                inventorySettings.BagCapacity is <1 or >1024)
            {
                reply=Refuse(0x203);return true;
            }
            if(state.Value.ClassStats is not { } stats || stats.Level<item.BuyDemandLevel.GetValueOrDefault())
            {reply=Refuse(0x211);return true;}
            // Native affordability is checked on the requested lot before MaxLot cap.
            if(state.Value.Money is not long balance || lot>(ulong)(balance/item.BuyPrice.GetValueOrDefault()))
            {reply=Refuse(0x20B);return true;}
            var inventory=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route);
            if(inventory is null){reply=Refuse(0x203);return true;}
            var planned=inventory.PlanMerchantPurchase(item,lot,inventorySettings.BagCapacity,out _,out var cell,out long cost);
            if(planned!=Outcome.Ok || cell is null)
            {reply=Refuse(planned==Outcome.Full?(ushort)0x20A:(ushort)0x203);return true;}
            var address=new ZoneItemAddress(9,cell.Slot);
            var delta=ZoneInventoryCodec.Cell(address,address,cell,inventorySettings.Attributes);
            if(delta is null){reply=Refuse(0x203);return true;}
            var result=owner.Roster.PurchaseOwnedMerchantItem(AccountId,WorldNumber,route,itemId,lot,
                catalog,inventorySettings.BagCapacity,out var acquired);
            if(result!=Outcome.Ok){reply=Refuse(result==Outcome.Full?(ushort)0x20A:(ushort)0x203);return true;}
            if(acquired!=cell) throw new InvalidOperationException("Merchant cell allocation invariant broken");
            reply=new[]{delta,ZoneMerchantCodec.Balance(balance-cost),ZoneInventoryCodec.Ack(0x3004,0x201)};
            return true;
        }

        // Original NC_ITEM_SELL_REQ: bag slot u8 + requested lot u32.
        // Partial and whole plain-stack sale share the same durable transaction.
        // Native sold-item history and repurchase are separate pending mechanisms.
        public bool TryHandleMerchantSale(FiestaPacket packet,ZonePortalSettings settings,
            ZoneInventorySettings inventorySettings,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded || selected is not CombatRoute route ||
                !ZoneMerchantCodec.TryReadSale(packet,out var slot,out var lot)) return false;
            IReadOnlyList<FiestaPacket> Refuse(ushort code)=>new[]{ZoneInventoryCodec.Ack(0x3005,code)};
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            if(openMerchant is not { } menu || menu.Route!=route || state is null ||
                state.Value.State.Hp==0 || !state.Value.State.Eligible ||
                !WithinMerchantRange(state.Value.Position,menu.Origin) ||
                !NpcMerchantCatalog.IsOrdinaryTradeMerchant(menu.Npc) || settings.Merchants?.Find(menu.Npc.MobName) is null)
            {CloseMerchant();reply=Refuse(0x382);return true;}
            if(slot>=inventorySettings.BagCapacity){reply=Refuse(0x384);return true;}
            var cell=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route)?.Cells.SingleOrDefault(c=>c.Box==9 && c.Slot==slot);
            if(cell is null || inventorySettings.Catalog is not { } catalog ||
                catalog.Find(cell.ItemId) is not { } item)
            {reply=Refuse(0x383);return true;}
            if(!catalog.CanNpcSell(cell.ItemId)){reply=Refuse(0x38F);return true;}
            if(item.SellPrice is not >0 || lot==0 || !PlainMerchantItem.CanSell(item,cell.Lot))
            {reply=Refuse(0x385);return true;}
            int quantity=(int)Math.Min((uint)cell.Lot,lot);
            long proceeds=checked(quantity*item.SellPrice.Value);
            if(state.Value.Money is not long balance || proceeds>uint.MaxValue || proceeds>long.MaxValue-balance)
            {reply=Refuse(0x382);return true;}
            var address=new ZoneItemAddress(9,slot);
            var delta=ZoneInventoryCodec.Cell(address,address,
                quantity==cell.Lot?null:cell with {Lot=cell.Lot-quantity},inventorySettings.Attributes);
            if(delta is null){reply=Refuse(0x383);return true;}
            if(owner.Roster.SellOwnedMerchantLot(AccountId,WorldNumber,route,slot,lot,catalog)!=Outcome.Ok)
            {reply=Refuse(0x382);return true;}
            reply=new[]{delta,ZoneMerchantCodec.Balance(balance+proceeds),ZoneInventoryCodec.Ack(0x3005,0x381)};
            return true;
        }

        internal PortalRequest BeginZonePortal(int portalId, Func<int, PortalAccessProfile?> access) =>
            IsZoneLoaded && selected is CombatRoute route
                ? owner.Roster.BeginOwnedPortal(AccountId, WorldNumber, route, portalId, access)
                : new(Outcome.Missing, null);

        internal Outcome ConfirmZonePortal(PortalPrompt prompt, bool accept,
            Func<int, PortalAccessProfile?> access, out CombatRoute? next)
        {
            next = null;
            if (!IsZoneLoaded || selected is not CombatRoute route || prompt.Route != route)
                return Outcome.Missing;
            var result = owner.Roster.ConfirmOwnedPortal(AccountId, WorldNumber, route,
                prompt.Id, accept, access, out next);
            if (result == Outcome.Ok && accept && next.HasValue)
            {
                selected = next;
                ResetZoneLoad();
            }
            return result;
        }

        internal PursuitPoint? ArrivalPosition(CombatRoute route) =>
            owner.IsActive(this) && selected == route
                ? owner.Roster.CaptureOwned(AccountId, WorldNumber, route)?.Position : null;

        // Called only after the configured host independently admits the replacement peer.
        // Match the exact active transferred route, owned character and reference data.
        internal bool ValidateTransferredZoneEntry(CombatRoute route, FiestaPacket packet, ZoneDataIntegrity integrity)
        {
            if (!CanBeginInitialLoad(route) || !ZoneEntryCodec.TryReadMapLogin(packet, out var request) ||
                request is null || request.WorldHandle != Handle || !integrity.Matches(request))
                return false;
            var character = ListCharacters().SingleOrDefault(c => c.CharacterId == route.CharacterId);
            return character is not null &&
                string.Equals(character.Name, request.CharacterName, StringComparison.Ordinal);
        }

        internal bool PrepareSameZoneReload(CombatRoute route)
        {
            if (!CanBeginInitialLoad(route)) return false;
            preparedLoad = route;
            return true;
        }

        // Recheck the selection at use time; a saved handle is not attack authorization.
        public int? ResolveSelectedMob(int radius) => selectedTarget is ushort handle
            ? ResolveVisibleMob(handle, radius) : null;

        // Start/stop commands carry no target or client clock. A trusted host drives the attack tick.
        private bool CanAttackWhileMoving=>owner.Roster.EquipmentCatalog is {} catalog&&selected is CombatRoute route&&
            owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route) is {} inventory&&catalog.CanAttackWhileMoving(inventory);

        internal IReadOnlyList<FiestaPacket> InterruptNormalAttackForMovement()
        {
            if(!normalAttackActive||CanAttackWhileMoving)return Array.Empty<FiestaPacket>();
            normalAttackActive=false;
            return new[]{ZoneNormalAttackCodec.EncodeStop(Handle)};
        }

        public bool TryHandleNormalAttackCommand(FiestaPacket packet, int radius,bool moving=false)
        {
            if (!IsZoneLoaded || !packet.Payload.IsEmpty) return false;
            if (packet.Opcode == 0x2432)
            {
                normalAttackActive = false;
                return true;
            }
            if (packet.Opcode != 0x242B) return false;
            if (ZoneAttackRestricted || moving&&!CanAttackWhileMoving || ResolveSelectedMob(radius) is null)
            {
                normalAttackActive = false;
                return true;
            }
            if (!normalAttackActive)
            {
                attackSequence = unchecked((byte)(attackSequence + 1));
                damageIndex = 0;
            }
            normalAttackActive = true;
            return true;
        }

        public PlayerAttackAttempt TickNormalAttack(int radius, int nowTenths)
        {
            if(ZoneAttackRestricted)
            {
                normalAttackActive=false;
                return new(Outcome.Blocked,null);
            }
            if (!normalAttackActive || selected is not CombatRoute route ||
                ResolveSelectedMob(radius) is not int mobId)
            {
                normalAttackActive = false;
                return new(Outcome.Missing, null);
            }
            // Existing engine owns cooldown, range, line of sight, damage and rewards.
            var result = owner.Roster.AttackOwned(AccountId, WorldNumber, route, mobId, nowTenths);
            if (result.Hit?.Killed == true || result.Outcome is Outcome.Missing or Outcome.Invalid)
                normalAttackActive = false;
            if (result.Hit?.Killed == true) selectedTarget = null;
            return result;
        }

        // Presentation uses the same original equipped weapon interval as the
        // host's authoritative normal-attack cooldown.
        public ushort? NormalAttackSpeed(InventoryItemCatalog? catalog)
            => catalog is not null && selected is CombatRoute route &&
               owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route) is { } inventory
                ? catalog.NormalAttackIntervalMs(inventory) : null;

        // Wire-facing overload: only a successful server tick yields damage packets.
        // Animation duration is a trusted host profile, not a client input or cooldown override.
        public PlayerAttackAttempt TickNormalAttack(int radius, int nowTenths, ushort attackSpeedMs,
            out IReadOnlyList<FiestaPacket> reply,bool moving=false)
        {
            reply = Array.Empty<FiestaPacket>();
            if (attackSpeedMs == 0) return new(Outcome.Invalid, null);
            if(normalAttackActive&&(ZoneAttackRestricted||moving&&!CanAttackWhileMoving))
            {
                normalAttackActive=false;
                reply=new[]{ZoneNormalAttackCodec.EncodeStop(Handle)};
                return new(Outcome.Blocked,null);
            }
            ushort? target = selectedTarget;
            var before = selected is CombatRoute initialRoute
                ? owner.Roster.CaptureOwned(AccountId, WorldNumber, initialRoute) : null;
            var result = TickNormalAttack(radius, nowTenths);
            if (result.Outcome != Outcome.Ok || result.Hit is not PlayerHitResult hit || target is not ushort defender)
                return result;
            damageIndex = unchecked((byte)(damageIndex + 1));
            reply = ZoneNormalAttackCodec.EncodeHit(Handle, defender, hit, attackSpeedMs,
                hit.HpOrder, damageIndex, attackSequence);
            if (hit.ExperienceAwarded > 0 && before?.ExperienceBand is CharacterExperienceBand oldBand &&
                selected is CombatRoute currentRoute &&
                owner.Roster.CaptureOwnedParameters(AccountId, WorldNumber, currentRoute) is CombatCharacterState after &&
                after.ExperienceBand is CharacterExperienceBand newBand && newBand.Level > oldBand.Level)
            {
                var character = ListCharacters().Single(c => c.CharacterId == currentRoute.CharacterId);
                var packets = reply.ToList();
                // XP and level events are queued by the reference client against the dying monster.
                int xpIndex = packets.FindIndex(p => p.Opcode == 0x240B);
                packets.Insert(xpIndex + 1, ZoneMapLoadCodec.EncodeLevelUp(character, after, defender));
                if(after.FreeRemaining is byte remain)
                    packets.Insert(xpIndex + 2,new FiestaPacket(0x105B,new[]{remain}));
                reply = packets.AsReadOnly();
            }
            return result;
        }

        public bool TryHandleNormalAttackCommand(FiestaPacket packet, int radius,
            out IReadOnlyList<FiestaPacket> reply,bool moving=false)
        {
            reply = Array.Empty<FiestaPacket>();
            if (!TryHandleNormalAttackCommand(packet, radius,moving)) return false;
            if (packet.Opcode == 0x2432 || packet.Opcode==0x242B&&(ZoneAttackRestricted||moving&&!CanAttackWhileMoving))
                reply = Array.AsReadOnly(new[] { ZoneNormalAttackCodec.EncodeStop(Handle) });
            return true;
        }

        // Only the existing persistent plain-item operations are exposed. A response
        // is prepared before committing, so an unencodable item cannot be moved on wire.
        // Publish only physical item drops in the current authoritative map view.
        // ITEMONFIELD adds an already existing object without waiting on a death animation.
        public IReadOnlyList<FiestaPacket> SyncItemSight(int radius)
        {
            if (!IsZoneLoaded || selected is not CombatRoute route)
                return Array.Empty<FiestaPacket>();
            var drops = owner.Roster.CaptureOwnedVisibleItemDrops(AccountId, WorldNumber, route, radius);
            if (drops is null) return Array.Empty<FiestaPacket>();
            var handles = owner.HandlesFor(route.MapId);
            handles.RetireMissingDrops(id => owner.Roster.GroundDropExists(route.MapId, id));
            var current = new Dictionary<ushort, (long Id, bool CanLoot)>();
            var additions = new List<byte[]>();
            foreach (var drop in drops)
            {
                ushort? sourceHandle=drop.MobId==0?drop.Owner.Handle:handles.Mob(drop.MobId);
                if (drop.Position.X < 0 || drop.Position.Y < 0 ||
                    handles.Drop(drop.Id) is not ushort handle || sourceHandle is not ushort mobHandle)
                    continue;
                var state = (drop.Id, drop.CanLoot(route.Identity));
                current.Add(handle, state);
                if (!advertisedDrops.TryGetValue(handle, out var previous) || previous != state)
                    additions.Add(ZoneLootCodec.EncodeRecord(handle, drop, mobHandle, state.Item2));
            }
            var replies = advertisedDrops.Where(kv => !current.TryGetValue(kv.Key, out var state) || state.Id != kv.Value.Id)
                .Select(kv => ZoneLootCodec.Remove(kv.Key)).ToList();
            foreach (var batch in additions.Chunk(255))
                replies.Add(ZoneLootCodec.OnField(batch));
            advertisedDrops.Clear();
            foreach (var pair in current) advertisedDrops.Add(pair.Key, pair.Value);
            return replies.AsReadOnly();
        }

        // Native item-drop request opens a server-owned confirmation, then the
        // exact same loaded scene and owned cell are rechecked on menu answer.
        public bool TryBeginItemDrop(FiestaPacket packet,ZoneInventorySettings settings,
            ZonePortalSettings? portals,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded||selected is not CombatRoute route||
                !ZoneLootCodec.TryReadDrop(packet,out var address,out uint lot,out _,out _))return false;
            IReadOnlyList<FiestaPacket> Refuse(ushort code)=>new[]{ZoneLootCodec.DropAck(code)};
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            if(state is not {} current||current.State.Hp<=0||!current.State.Eligible||pendingScroll is not null||
                HasPendingItemDrop)
            {reply=Refuse(0x302);return true;}
            if(portals?.CanDropItems?.Invoke(route.MapId)==false)
            {reply=Refuse(0x30E);return true;}
            if(address.Box==9?address.Slot>=settings.BagCapacity:
                address.Box!=8||!PlainEquipmentLayout.IsSlot(address.Slot))
            {reply=Refuse(0x303);return true;}
            var cell=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route)?.Cells.SingleOrDefault(
                c=>c.Box==address.Box&&c.Slot==address.Slot);
            if(cell is null||lot==0||lot>(uint)cell.Lot||settings.Catalog is not {} catalog||
                catalog.Find(cell.ItemId) is not {MaxLot:>0} def||lot>(uint)def.MaxLot.Value)
            {reply=Refuse(0x303);return true;}
            if(cell.Box==9&&owner.Roster.OwnedRideSlotLocked(AccountId,WorldNumber,route,cell.Slot))
            {reply=Refuse(0x30F);return true;}
            if(!catalog.CanDrop(cell.ItemId,cell.Riding?.Bound)||
                cell.Riding is {} ride&&(!ride.CanBeGroundItem||lot!=1))
            {reply=Refuse(0x30D);return true;}
            // Preflight the actual instance, not a freshly initialized mount.
            if(settings.Attributes(new InitialItemCell(9,0,cell.ItemId,(int)lot){Riding=cell.Riding}) is null)
            {reply=Refuse(0x30D);return true;}
            pendingItemDrop=new(route,cell,(int)lot);
            CloseMerchant();
            reply=new[]{ZoneLootCodec.DropMenu(current.Position),ZoneLootCodec.DropAck(0x301)};
            return true;
        }

        public bool TryConfirmItemDrop(FiestaPacket packet,ZoneInventorySettings settings,
            ZonePortalSettings? portals,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(packet.Opcode!=0x3C02||packet.Payload.Length!=1)return false;
            var pending=pendingItemDrop;
            pendingItemDrop=null;
            if(pending is null)return true;
            if(packet.Payload.Span[0]!=0)
            {
                reply=new[]{ZoneInventoryCodec.Ack(0x3025,0x1829)};
                return true;
            }
            reply=new[]{ZoneLootCodec.DropAck(0x30D)};
            if(!IsZoneLoaded||selected!=pending.Route||settings.Catalog is not {} catalog||
                portals?.CanDropItems?.Invoke(pending.Route.MapId)==false)return true;
            var route=pending.Route;
            var inventory=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route);
            var cell=pending.Cell;
            if(inventory is null||!inventory.Cells.Contains(cell))return true;
            var address=new ZoneItemAddress(cell.Box,cell.Slot);
            var remaining=pending.Quantity==cell.Lot?null:cell with {Lot=cell.Lot-pending.Quantity};
            var delta=ZoneInventoryCodec.Cell(address,address,remaining,settings.Attributes);
            if(delta is null)return true;
            FiestaPacket? parameterChange=null;
            if(cell.Box==8)
            {
                var proposed=new CharacterInventory(inventory.Cells.Where(c=>c!=cell).ToArray());
                var parameters=owner.Roster.CaptureOwnedParameters(AccountId,WorldNumber,route);
                parameterChange=ZoneMapLoadCodec.EncodeEquipmentParameterChange(
                    owner.Roster.ProjectEquipmentParameters(inventory,catalog,parameters?.LearnedPassiveSkills),
                    owner.Roster.ProjectEquipmentParameters(proposed,catalog,parameters?.LearnedPassiveSkills),parameters);
            }
            var beforeDrop=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            var result=owner.Roster.DropOwnedItem(AccountId,WorldNumber,route,cell,pending.Quantity,catalog);
            if(result!=Outcome.Ok)
            {
                reply=new[]{ZoneLootCodec.DropAck(result==Outcome.Full?(ushort)0x304:
                    result==Outcome.Blocked?(ushort)0x305:(ushort)0x30D)};
                return true;
            }
            var packets=new List<FiestaPacket>{delta};
            if(cell.Box==8)
            {
                if(normalAttackActive){normalAttackActive=false;packets.Add(ZoneNormalAttackCodec.EncodeStop(Handle));}
                var appearance=new byte[3];
                BinaryPrimitives.WriteUInt16LittleEndian(appearance,Handle);
                appearance[2]=(byte)cell.Slot;
                if(PlainEquipmentLayout.AvatarIndex(cell.Slot)>=0)packets.Add(new FiestaPacket(0x1C04,appearance));
                if(parameterChange is not null)packets.Add(parameterChange);
                AppendEquipmentResourceChanges(packets,route,beforeDrop);
            }
            reply=packets.AsReadOnly();
            return true;
        }

        public bool TryHandlePickupCommand(FiestaPacket packet, ZoneInventorySettings settings,
            int sightRadius, out IReadOnlyList<FiestaPacket> reply)
        {
            reply = Array.Empty<FiestaPacket>();
            if (!IsZoneLoaded || selected is not CombatRoute route ||
                packet.Opcode != 0x3009 || packet.Payload.Length != 2 ||
                settings.BagCapacity is < 1 or > 1024 || settings.PickupRange is < 1 or > 1_000_000)
                return false;
            ushort handle = BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span);
            reply = Array.AsReadOnly(new[] { ZoneLootCodec.PickupAck(0x34B, missingHandle: handle) });
            if (!advertisedDrops.TryGetValue(handle, out var advertised)) return true;
            long dropId = advertised.Id;
            var drops = owner.Roster.CaptureOwnedVisibleItemDrops(AccountId, WorldNumber, route, sightRadius);
            var drop = drops?.FirstOrDefault(d => d.Id == dropId);
            if (drop is not MapLootDrop found || found.Id <= 0 ||
                found.Item is not MapItemReward item || !item.IsValid) return true;
            reply = Array.AsReadOnly(new[] { ZoneLootCodec.PickupAck(0x345) });
            if (!found.CanLoot(route.Identity)) return true;
            reply = Array.AsReadOnly(new[] { ZoneLootCodec.PickupAck(0x343) });
            var inventory = owner.Roster.CaptureOwnedInventory(AccountId, WorldNumber, route);
            if (settings.Catalog is not { } catalog || catalog.Find(item.ItemId) is not { } definition || inventory is null)
                return true;
            var plan=inventory.PlanLootPickup(item,definition,settings.BagCapacity,out _,out var acquired);
            if (plan==Outcome.Full)
            {
                reply = Array.AsReadOnly(new[] { ZoneLootCodec.PickupAck(0x346) });
                return true;
            }
            if(plan!=Outcome.Ok || acquired is null)return true;
            var address = new ZoneItemAddress(9, acquired.Slot);
            var delta = ZoneInventoryCodec.Cell(address, address, acquired, settings.Attributes);
            if (delta is null) return true;
            // The serial domain rechecks current owner, life, range, line of sight,
            // catalog and capacity, then transfers the real lot exactly once.
            var result = owner.Roster.LootOwnedItem(AccountId, WorldNumber, route, dropId,
                settings.PickupRange, catalog, settings.BagCapacity);
            if (result != Outcome.Ok)
            {
                ushort error = result switch
                {
                    Outcome.Missing => 0x34B, Outcome.NotOwner => 0x345,
                    Outcome.OutOfRange => 0x344, Outcome.Full => 0x346, _ => 0x343
                };
                reply = Array.AsReadOnly(new[] { ZoneLootCodec.PickupAck(error,
                    missingHandle: error == 0x34B ? handle : ushort.MaxValue) });
                return true;
            }
            advertisedDrops.Remove(handle);
            owner.HandlesFor(route.MapId).RetireDrop(dropId);
            reply = Array.AsReadOnly(new[] { delta, ZoneLootCodec.Remove(handle),
                ZoneLootCodec.PickupAck(0x341, item) });
            return true;
        }

        public bool TryHandleEmpowerment(FiestaPacket packet,ZoneInventorySettings? settings,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded||selected is not CombatRoute route||packet.Opcode!=0x4811||packet.Payload.Length!=6)return false;
            var body=packet.Payload.Span;
            ushort id=BinaryPrimitives.ReadUInt16LittleEndian(body);
            var plus=new SkillEmpowerment(BinaryPrimitives.ReadUInt16LittleEndian(body[2..]));
            var minus=new SkillEmpowerment(BinaryPrimitives.ReadUInt16LittleEndian(body[4..]));
            var packets=new List<FiestaPacket>();
            if(minus.IsValid&&minus.Total>0&&settings?.Catalog?.FindByIndex("SkillReloadbundleOne") is {} def)
            {
                int left=minus.Total;
                foreach(var cell in (owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route)?.Cells??
                    Array.Empty<CharacterItemCell>()).Where(c=>c.Box==9&&c.ItemId==def.Id).OrderBy(c=>c.Slot))
                {
                    int count=Math.Min(left,cell.Lot);
                    var address=new ZoneItemAddress(9,cell.Slot);
                    var delta=ZoneInventoryCodec.Cell(address,address,count==cell.Lot?null:cell with {Lot=cell.Lot-count},settings.Attributes);
                    if(delta is null){packets.Clear();break;}
                    packets.Add(delta);left-=count;if(left==0)break;
                }
                if(left!=0){reply=new[]{EmpowermentAck(id,0x886)};return true;}
            }
            ushort result=owner.Roster.AllocateOwnedEmpowerment(AccountId,WorldNumber,route,id,plus,minus,
                settings?.Catalog,out byte remaining);
            if(result!=0x881)packets.Clear();
            packets.Add(EmpowermentAck(id,result));
            if(result==0x881)packets.Add(new(0x4810,new[]{remaining}));
            reply=packets.AsReadOnly();return true;
        }

        private static FiestaPacket EmpowermentAck(ushort id,ushort error)
        {
            var body=new byte[4];BinaryPrimitives.WriteUInt16LittleEndian(body,id);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),error);return new(0x4814,body);
        }

        public bool TryHandleFreeStat(FiestaPacket packet, ZoneInventorySettings? settings,
            out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded||selected is not CombatRoute route||packet.Payload.Length!=1||
                packet.Opcode is not (0x105C or 0x1062))return false;
            byte index=packet.Payload.Span[0];
            bool decrease=packet.Opcode==0x1062;
            bool Fail(ushort error,out IReadOnlyList<FiestaPacket> result)
            {
                var body=new byte[2];BinaryPrimitives.WriteUInt16LittleEndian(body,error);
                result=new[]{new FiestaPacket(decrease?(ushort)0x1067:(ushort)0x1061,body)};
                return true;
            }
            FiestaPacket? cellDelta=null;
            ushort? slot=null;
            if(decrease&&settings?.Catalog?.FindByIndex("FreeStatusReloadOne") is { } def)
            {
                var cell=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route)?.Cells
                    .Where(c=>c.Box==9&&c.ItemId==def.Id).OrderBy(c=>c.Slot).FirstOrDefault();
                if(cell is not null)
                {
                    slot=cell.Slot;var address=new ZoneItemAddress(9,cell.Slot);
                    cellDelta=ZoneInventoryCodec.Cell(address,address,cell.Lot==1?null:cell with {Lot=cell.Lot-1},settings.Attributes);
                    if(cellDelta is null)return Fail(0xAC7,out reply);
                }
            }
            ushort error=owner.Roster.ChangeOwnedFreeStat(AccountId,WorldNumber,route,index,decrease,slot);
            if(error!=0)return Fail(error,out reply);
            var character=ListCharacters().Single(c=>c.CharacterId==route.CharacterId);
            var state=owner.Roster.CaptureOwnedParameters(AccountId,WorldNumber,route)!.Value;
            var packets=new List<FiestaPacket>{new(decrease?(ushort)0x1065:(ushort)0x105F,new[]{index})};
            if(cellDelta is not null)packets.Add(cellDelta);
            packets.AddRange(ZoneMapLoadCodec.EncodeInitialRefresh(character,state).Where(p=>p.Opcode!=0x245F));
            reply=packets.AsReadOnly();
            return true;
        }

        // A single map actor owns the preflight, durable commit and reply.
        // Cell deltas are prepared before mutation. Lot-only changes keep their
        // own addresses (no shortcut swap); real moves/exchanges keep the old contract.
        public bool TryHandleBagRelocation(FiestaPacket packet,ZoneInventorySettings settings,
            out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded||selected is not CombatRoute route||settings.BagCapacity is <1 or >1024)return false;
            bool split=packet.Opcode==0x300D;
            ZoneItemAddress from,to;
            uint? lot=null;
            if(split)
            {
                if(!ZoneInventoryCodec.TryReadSplit(packet,out from,out to,out uint amount))return false;
                lot=amount;
            }
            else
            {
                if(packet.Opcode!=0x300B||packet.Payload.Length!=4)return false;
                from=ZoneItemAddress.Decode(BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span));
                to=ZoneItemAddress.Decode(BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[2..]));
            }
            ushort ack=split?(ushort)0x300E:(ushort)0x300C;
            ushort success=split?(ushort)0x441:(ushort)0x241;
            ushort failure=split?(ushort)0x447:(ushort)0x242;
            reply=new[]{ZoneInventoryCodec.Ack(ack,failure)};
            if(from.Box!=9||to.Box!=9||from.Slot>=settings.BagCapacity||to.Slot>=settings.BagCapacity)
                return true;
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            var inventory=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route);
            if(state is not {} current||current.State.Hp<=0||!current.State.Eligible||inventory is null||
                pendingScroll is not null)return true;
            if(from==to)
            {
                if(!split)reply=new[]{ZoneInventoryCodec.Ack(ack,success)};
                return true;
            }
            if(inventory.PlanBagRelocation(from.Slot,to.Slot,settings.Catalog,settings.BagCapacity,lot,
                out var proposed,out bool exchange)!=Outcome.Ok||proposed is null)return true;
            CharacterItemCell? At(ZoneItemAddress address)=>proposed.Cells.SingleOrDefault(
                c=>c.Box==address.Box&&c.Slot==address.Slot);
            // Full merge consumes the source slot: preserve the relocation
            // pairing so the client can retarget its shortcut to the survivor.
            bool paired=exchange||(!split&&At(from) is null);
            var first=ZoneInventoryCodec.Cell(paired?to:from,from,At(from),settings.Attributes);
            var second=ZoneInventoryCodec.Cell(paired?from:to,to,At(to),settings.Attributes);
            if(first is null||second is null)return true;
            var result=owner.Roster.RelocateOwnedBagStack(AccountId,WorldNumber,route,
                from.Slot,to.Slot,settings.Catalog,settings.BagCapacity,lot);
            if(result!=Outcome.Ok)return true;
            reply=new[]{first,second,ZoneInventoryCodec.Ack(ack,success)};
            return true;
        }

        public bool TryHandleInventoryCommand(FiestaPacket packet, ZoneInventorySettings settings,
            out IReadOnlyList<FiestaPacket> reply)
        {
            reply = Array.Empty<FiestaPacket>();
            if (!IsZoneLoaded || selected is not CombatRoute route ||
                settings.BagCapacity is < 1 or > 1024) return false;
            if(packet.Opcode is 0x300B or 0x300D)
                return TryHandleBagRelocation(packet,settings,out reply);
            var body = packet.Payload.Span;
            ushort ack, success, failure;
            ZoneItemAddress from, to;
            var inventory = owner.Roster.CaptureOwnedInventory(AccountId, WorldNumber, route);
            var state = owner.Roster.CaptureOwned(AccountId, WorldNumber, route);
            if (inventory is null || state is null) return false;
            CharacterItemCell? At(ZoneItemAddress address) => inventory.Cells.SingleOrDefault(
                c => c.Box == address.Box && c.Slot == address.Slot);
            CharacterInventory? equipPlan=null;
            ushort? requestedRing=null;
            IReadOnlyList<EquipmentDisplacement> conflicts=Array.Empty<EquipmentDisplacement>();
            switch (packet.Opcode)
            {
                case 0x300F:
                case 0x3010:
                    if(body.Length!=(packet.Opcode==0x3010?2:1))return false;
                    if(packet.Opcode==0x3010)requestedRing=body[1];
                    ack = 0x3011; success = 0x281; failure = 0x285;
                    from = new(9, body[0]);
                    ushort destinationSlot=0;
                    if(settings.Catalog is {} planCatalog&&SelectedCharacter()?.Appearance is {} equipAppearance)
                        equipPlan=inventory.PlanEquip(from.Slot,planCatalog,equipAppearance.Class,
                            state.Value.ExperienceBand?.Level??(byte)1,settings.BagCapacity,out destinationSlot,out conflicts,requestedRing);
                    to=new(8,destinationSlot);
                    break;
                case 0x3012:
                    if (body.Length != 2) return false;
                    ack = 0x3013; success = 0x2C1; failure = 0x2C4;
                    from = new(8, body[0]);
                    to = new(9, body[1]);
                    break;
                default: return false;
            }
            reply = Array.AsReadOnly(new[] { ZoneInventoryCodec.Ack(ack, failure) });
            bool ValidAddress(ZoneItemAddress a) => a.Box == 9
                ? a.Slot < settings.BagCapacity : a.Box == 8 && PlainEquipmentLayout.IsSlot(a.Slot);
            if (state.Value.State.Hp <= 0 || !ValidAddress(from) || !ValidAddress(to)) return true;
            if (from == to)
            {
                reply = Array.AsReadOnly(new[] { ZoneInventoryCodec.Ack(ack, success) });
                return true;
            }
            var source = At(from);
            var destination = At(to);
            if (source is null || (destination is not null && packet.Opcode == 0x3012)) return true;
            var moved = source with { Box = to.Box, Slot = to.Slot };
            var displaced = destination is null ? null : destination with { Box = from.Box, Slot = from.Slot };
            var first = ZoneInventoryCodec.Cell(to, from, displaced, settings.Attributes);
            var second = ZoneInventoryCodec.Cell(from, to, moved, settings.Attributes);
            if (first is null || second is null) return true;
            var conflictPackets=new List<FiestaPacket>();
            foreach(var conflict in conflicts)
            {
                var oldAddress=new ZoneItemAddress(8,conflict.Worn.Slot);
                var bagAddress=new ZoneItemAddress(9,conflict.Bag.Slot);
                var clear=ZoneInventoryCodec.Cell(bagAddress,oldAddress,null,settings.Attributes);
                var fill=ZoneInventoryCodec.Cell(oldAddress,bagAddress,conflict.Bag,settings.Attributes);
                if(clear is null||fill is null)return true;
                conflictPackets.Add(clear);conflictPackets.Add(fill);
            }
            // Preflight the same catalogue projection as initial map load.
            // Both the inventory exchange and the stat delta must be valid
            // before publishing the durable equipment transaction.
            FiestaPacket? parameterChange=null;
            if(packet.Opcode is 0x300F or 0x3010 or 0x3012)
            {
                if(settings.Catalog is not { } equipmentCatalog)return true;
                var proposed=packet.Opcode is 0x300F or 0x3010?equipPlan:
                    new CharacterInventory(inventory.Cells.Select(c=>c==source?moved:
                    c==destination?displaced!:c).ToArray());
                if(proposed is null)return true;
                var parameters=owner.Roster.CaptureOwnedParameters(AccountId,WorldNumber,route);
                var beforeGear=owner.Roster.ProjectEquipmentParameters(inventory,equipmentCatalog,parameters?.LearnedPassiveSkills);
                var afterGear=owner.Roster.ProjectEquipmentParameters(proposed,equipmentCatalog,parameters?.LearnedPassiveSkills);
                parameterChange=ZoneMapLoadCodec.EncodeEquipmentParameterChange(beforeGear,afterGear,parameters);
            }
            Outcome outcome = packet.Opcode switch
            {
                0x300F or 0x3010 when settings.Catalog is { } catalog =>
                    owner.Roster.EquipOwnedWeapon(AccountId, WorldNumber, route, from.Slot, catalog,
                        state.Value.ExperienceBand?.Level ?? (byte)1,settings.BagCapacity,requestedRing),
                0x3012 => owner.Roster.UnequipOwnedWeapon(AccountId, WorldNumber, route, from.Slot, to.Slot),
                _ => Outcome.Invalid
            };
            if (outcome != Outcome.Ok) return true;
            var packets = new List<FiestaPacket>(conflictPackets){first,second};
            if (packet.Opcode is 0x300F or 0x3010 or 0x3012)
            {
                if (normalAttackActive)
                {
                    normalAttackActive = false;
                    packets.Add(ZoneNormalAttackCodec.EncodeStop(Handle));
                }
                // Update only the affected equipment appearance, not every other slot.
                ushort slot = packet.Opcode is 0x300F or 0x3010 ? to.Slot : from.Slot;
                if (packet.Opcode is 0x300F or 0x3010)
                {
                    foreach(var conflict in conflicts.Where(c=>PlainEquipmentLayout.AvatarIndex(c.Worn.Slot)>=0))
                    {
                        var clearAppearance=new byte[3];
                        BinaryPrimitives.WriteUInt16LittleEndian(clearAppearance,Handle);
                        clearAppearance[2]=(byte)conflict.Worn.Slot;
                        packets.Add(new FiestaPacket(0x1C04,clearAppearance));
                    }
                    if(PlainEquipmentLayout.AvatarIndex(moved.Slot)>=0)
                        packets.Add(ZoneMapLoadCodec.EncodeWornAppearance(Handle,moved,settings.Catalog));
                }
                else if(PlainEquipmentLayout.AvatarIndex(slot)>=0)
                {
                    var appearance = new byte[3];
                    BinaryPrimitives.WriteUInt16LittleEndian(appearance, Handle);
                    appearance[2] = (byte)slot;
                    packets.Add(new FiestaPacket(0x1C04, appearance));
                }
                if(parameterChange is not null)packets.Add(parameterChange);
                AppendEquipmentResourceChanges(packets,route,state);
            }
            packets.Add(ZoneInventoryCodec.Ack(ack, success));
            reply = packets.AsReadOnly();
            return true;
        }

        private void AppendEquipmentResourceChanges(List<FiestaPacket> packets,CombatRoute route,CombatCharacterState? before)
        {
            var after=owner.Roster.CaptureOwned(AccountId,WorldNumber,route)
                ??throw new InvalidOperationException("Missing post-equipment state");
            if(before?.State.Hp!=after.State.Hp)
            {
                playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                packets.Add(ZoneMobMotionCodec.Health(after.State.Hp,playerHpOrder));
            }
            if(after.Spirit is {} sp&&before?.Spirit?.Current!=sp.Current)
                packets.Add(ZoneMagicSkillCodec.EncodeSpirit((uint)sp.Current));
        }

        // One native item-use reservation for scrolls and direct potions.
        // Resolve the current owned cell before choosing UseSkill or UsePotion.
        // The original server rechecks the cell after cast; commit is atomic.
        public bool TryHandleSkillScrollUse(FiestaPacket packet,ZoneInventorySettings settings,int nowTenths,
            out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded || selected is not CombatRoute route || nowTenths<0 ||
                !ZoneSkillScrollCodec.TryReadUse(packet,out var slot,out var box)) return false;
            if(box!=9 || slot>=settings.BagCapacity)
            {
                reply=new[]{ZoneSkillScrollCodec.Ack(0x702,ushort.MaxValue,box)};
                return true;
            }
            if(settings.Catalog is not { } catalog)
            {
                reply=new[]{ZoneSkillScrollCodec.Ack(0x70D,ushort.MaxValue,box)};
                return true;
            }
            var cell=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route)?.Cells
                .SingleOrDefault(c=>c.Box==9 && c.Slot==slot);
            var item=cell is null?null:catalog.Find(cell.ItemId);
            if(item is not null&&catalog.ResetFunction(item.Id) is {} reset)
            {
                if(pendingScroll is not null||HasPendingSkill||HasPendingItemDrop||
                    owner.Roster.OwnedRideCasting(AccountId,WorldNumber,route))
                {reply=new[]{ZoneSkillScrollCodec.Ack(0x70E,item.Id,box)};return true;}
                var address=new ZoneItemAddress(9,slot);
                var delta=ZoneInventoryCodec.Cell(address,address,
                    cell!.Lot==1?null:cell with {Lot=cell.Lot-1},settings.Attributes);
                if(delta is null){reply=new[]{ZoneSkillScrollCodec.Ack(0x702,item.Id,box)};return true;}
                ushort resetCode=owner.Roster.ResetOwnedParameters(AccountId,WorldNumber,route,slot,item.Id,catalog,out var remaining);
                if(resetCode!=0x700){reply=new[]{ZoneSkillScrollCodec.Ack(resetCode,item.Id,box)};return true;}
                var packets=new List<FiestaPacket>{delta,
                    new(reset==NativeItemReset.FreeStats?(ushort)0x900C:(ushort)0x900D,new[]{remaining}),
                    ZoneSkillScrollCodec.Ack(0x700,item.Id,box)};
                if(reset==NativeItemReset.FreeStats)
                {
                    var character=ListCharacters().Single(c=>c.CharacterId==route.CharacterId);
                    var state=owner.Roster.CaptureOwnedParameters(AccountId,WorldNumber,route)!.Value;
                    packets.AddRange(ZoneMapLoadCodec.EncodeInitialRefresh(character,state).Where(p=>p.Opcode!=0x245F));
                }
                reply=packets.AsReadOnly();return true;
            }
            if(item?.ClassicRide is not null)
            {
                if(pendingScroll is not null||HasPendingSkill||HasPendingItemDrop)
                {reply=new[]{ZoneInventoryCodec.Ack(0x2041,0x10c3)};return true;}
                var before=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
                var change=owner.Roster.StartOwnedRide(AccountId,WorldNumber,route,slot,nowTenths,stance);
                var ridePackets=ProjectRideChange(change,settings).ToList();
                if(change.Kind==ClassicRideChangeKind.Casting)
                {
                    if(normalAttackActive){normalAttackActive=false;ridePackets.Insert(0,ZoneNormalAttackCodec.EncodeStop(Handle));}
                    ridePackets.Insert(0,ZoneSkillScrollCodec.Ack(0x700,item.Id,9));
                }
                else if(change.Kind==ClassicRideChangeKind.Dismounted)
                {
                    ridePackets.Add(ZoneSkillScrollCodec.Ack(0x700,item.Id,9));
                    ridePackets.AddRange(SyncOwnedCurse());
                    AppendEquipmentResourceChanges(ridePackets,route,before);
                }
                reply=ridePackets.AsReadOnly();
                return true;
            }
            if(owner.Roster.OwnedRideCasting(AccountId,WorldNumber,route))
            {reply=new[]{ZoneSkillScrollCodec.Ack(0x70E,cell?.ItemId??ushort.MaxValue,box)};return true;}
            if(item is {ItemClass:22})
            {
                ushort feedCode=owner.Roster.CheckOwnedRideFood(AccountId,WorldNumber,route,slot,catalog,nowTenths,out var feedId);
                if(feedCode==0x700&&(pendingScroll is not null||HasPendingSkill||HasPendingItemDrop))feedCode=0x70E;
                if(feedCode==0x700&&nowTenths<nextScrollUseTick)feedCode=0x70D;
                if(feedCode!=0x700||owner.Roster.ScrollUseTiming is not {} feedTiming)
                {
                    reply=new[]{ZoneSkillScrollCodec.Ack(feedCode==0x700?(ushort)0x70D:feedCode,feedId,box)};
                    return true;
                }
                pendingScroll=new(slot,feedId,null,(long)nowTenths+feedTiming.CastTimeMs/100,RideFood:true);
                return true;
            }
            bool tableItem=item is {ItemClass:0,ItemUseSkill:"UsePotion" or "UseScroll"};
            var timing=tableItem?owner.Roster.TableConsumableTiming(item):owner.Roster.ScrollUseTiming;
            if(timing is null)
            {
                reply=new[]{ZoneSkillScrollCodec.Ack(0x70D,cell?.ItemId??ushort.MaxValue,box)};
                return true;
            }
            ushort itemId, skillId=ushort.MaxValue;
            ushort code=tableItem
                ? owner.Roster.CheckOwnedTableConsumable(AccountId,WorldNumber,route,slot,catalog,nowTenths,out itemId)
                : owner.Roster.CheckOwnedSkillScroll(AccountId,WorldNumber,route,slot,catalog,out itemId,out skillId);
            if(code==0x700 && (pendingScroll is not null || HasPendingSkill)) code=0x70E;
            if(code==0x700&&!tableItem&&(nowTenths<nextScrollUseTick||
                !owner.Roster.OwnedUseSkillAvailable(AccountId,WorldNumber,route,nowTenths)))code=0x70D;
            if(code!=0x700)
            {
                reply=new[]{ZoneSkillScrollCodec.Ack(code,itemId,box)};
                return true;
            }
            pendingScroll=new(slot,itemId,tableItem?null:skillId,(long)nowTenths+timing.CastTimeMs/100);
            return true;
        }

        public bool TryHandleItemUseAbort(FiestaPacket packet,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded || packet.Opcode!=0x3019 || !packet.Payload.IsEmpty) return false;
            pendingScroll=null;
            reply=InterruptClassicRideCast();
            return true;
        }

        public IReadOnlyList<FiestaPacket> TickSkillScroll(ZoneInventorySettings settings,int nowTenths)
        {
            if(IsZoneLoaded&&selected is {} rideRoute)
            {
                var before=owner.Roster.CaptureOwned(AccountId,WorldNumber,rideRoute);
                var ride=owner.Roster.TickOwnedRide(AccountId,WorldNumber,rideRoute,nowTenths);
                if(ride.Kind!=ClassicRideChangeKind.None)
                {
                    var ridePackets=ProjectRideChange(ride,settings).ToList();
                    if(ride.Kind is ClassicRideChangeKind.Dismounted or ClassicRideChangeKind.Expired)
                        ridePackets.AddRange(SyncOwnedCurse());
                    AppendEquipmentResourceChanges(ridePackets,rideRoute,before);
                    ridePackets.AddRange(TickPendingItemUse(settings,nowTenths));
                    return ridePackets.AsReadOnly();
                }
            }
            return TickPendingItemUse(settings,nowTenths);
        }

        private IReadOnlyList<FiestaPacket> TickPendingItemUse(ZoneInventorySettings settings,int nowTenths)
        {
            if(pendingScroll is not { } request || nowTenths<request.Due) return Array.Empty<FiestaPacket>();
            pendingScroll=null;
            if(!IsZoneLoaded || selected is not CombatRoute route || settings.Catalog is not { } catalog)
                return Array.Empty<FiestaPacket>();
            if(request.RideFood)
            {
                ushort feedCode=owner.Roster.CheckOwnedRideFood(AccountId,WorldNumber,route,request.Slot,catalog,nowTenths,out var foodId);
                if(feedCode!=0x700||foodId!=request.ItemId||owner.Roster.ScrollUseTiming is not {} feedTiming)
                    return new[]{ZoneSkillScrollCodec.Ack(feedCode==0x700?(ushort)0x702:feedCode,request.ItemId,9)};
                // Recheck actual slot and preflight its remaining wire value.
                var food=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route)?.Cells
                    .SingleOrDefault(c=>c.Box==9&&c.Slot==request.Slot&&c.ItemId==request.ItemId);
                var foodAddress=new ZoneItemAddress(9,request.Slot);
                if(food is null||ZoneInventoryCodec.Cell(foodAddress,foodAddress,food.Lot==1?null:food with {Lot=food.Lot-1},settings.Attributes) is null)
                    return new[]{ZoneSkillScrollCodec.Ack(0x702,request.ItemId,9)};
                var change=owner.Roster.FeedOwnedRideFood(AccountId,WorldNumber,route,request.Slot,request.ItemId,catalog,nowTenths);
                if(change.Kind!=ClassicRideChangeKind.Fed)
                    return new[]{ZoneSkillScrollCodec.Ack(change.Code,request.ItemId,9)};
                nextScrollUseTick=(long)nowTenths+feedTiming.CooldownMs/100;
                return new[]{ZoneSkillScrollCodec.Complete()}.Concat(ProjectRideChange(change,settings))
                    .Append(ZoneSkillScrollCodec.Ack(0x700,request.ItemId,9)).ToArray();
            }
            bool tableItem=request.SkillId is null;
            var timing=tableItem?owner.Roster.TableConsumableTiming(catalog.Find(request.ItemId)):owner.Roster.ScrollUseTiming;
            if(timing is null) return new[]{ZoneSkillScrollCodec.Ack(0x70D,request.ItemId,9)};
            ushort itemId,skillId=ushort.MaxValue;
            ushort code=tableItem
                ? owner.Roster.CheckOwnedTableConsumable(AccountId,WorldNumber,route,request.Slot,catalog,nowTenths,out itemId)
                : owner.Roster.CheckOwnedSkillScroll(AccountId,WorldNumber,route,request.Slot,catalog,out itemId,out skillId);
            if(itemId!=request.ItemId || (!tableItem && code==0x700 && skillId!=request.SkillId)) code=0x702;
            if(code!=0x700) return new[]{ZoneSkillScrollCodec.Ack(code,request.ItemId,9)};
            var inventory=owner.Roster.CaptureOwnedInventory(AccountId,WorldNumber,route);
            var cell=inventory?.Cells.SingleOrDefault(c=>c.Box==9 && c.Slot==request.Slot);
            if(cell is null || cell.Lot<=0) return new[]{ZoneSkillScrollCodec.Ack(0x703,request.ItemId,9)};
            var address=new ZoneItemAddress(9,request.Slot);
            var delta=ZoneInventoryCodec.Cell(address,address,
                cell.Lot==1 ? null : cell with {Lot=cell.Lot-1},settings.Attributes);
            if(delta is null) return new[]{ZoneSkillScrollCodec.Ack(0x702,request.ItemId,9)};
            if(tableItem)
            {
                var before=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
                if(owner.Roster.ConsumeOwnedTableConsumable(AccountId,WorldNumber,route,request.Slot,request.ItemId,catalog,nowTenths)!=Outcome.Ok)
                    return new[]{ZoneSkillScrollCodec.Ack(0x702,request.ItemId,9)};
                var after=owner.Roster.CaptureOwned(AccountId,WorldNumber,route)
                    ?? throw new InvalidOperationException("Missing post-potion state");
                var packets=new List<FiestaPacket>{ZoneSkillScrollCodec.Complete(),delta,
                    ZoneSkillScrollCodec.Ack(0x700,request.ItemId,9)};
                if(before?.State.Hp!=after.State.Hp)
                {
                    playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                    packets.Add(ZoneMobMotionCodec.Health(after.State.Hp,playerHpOrder));
                }
                if(after.Spirit is { } spirit && before?.Spirit?.Current!=spirit.Current)
                    packets.Add(ZoneMagicSkillCodec.EncodeSpirit((uint)spirit.Current));
                // Sync immediately even on the serial transport; the actor
                // also projects effective movement speed and peer states.
                if(after.AbnormalStates is {Count:>0}||before?.AbnormalStates is {Count:>0})
                    packets.AddRange(SyncOwnedCurse());
                return packets.AsReadOnly();
            }
            if(!owner.Roster.OwnedUseSkillAvailable(AccountId,WorldNumber,route,nowTenths))
                return new[]{ZoneSkillScrollCodec.Ack(0x70D,request.ItemId,9)};
            var result=owner.Roster.LearnOwnedSkillScroll(AccountId,WorldNumber,route,request.Slot,catalog,out var learned,out var passive,nowTenths);
            if(result!=Outcome.Ok) return new[]{ZoneSkillScrollCodec.Ack(0x702,request.ItemId,9)};
            nextScrollUseTick=(long)nowTenths+timing.CooldownMs/100;
            var learnedPackets=new List<FiestaPacket>{ZoneSkillScrollCodec.Complete(),delta,
                ZoneSkillScrollCodec.Ack(0x700,request.ItemId,9),ZoneSkillScrollCodec.Learned(learned,passive)};
            if(passive && owner.Roster.CaptureOwnedParameters(AccountId,WorldNumber,route) is {} passiveParameters)
            {
                var character=ListCharacters().Single(c=>c.CharacterId==route.CharacterId);
                learnedPackets.Add(ZoneMapLoadCodec.EncodeParameterRefresh(character,passiveParameters));
                projectedResourceBonus=passiveParameters.ResourceBonus;
            }
            return learnedPackets.AsReadOnly();
        }

        public IReadOnlyList<FiestaPacket> SyncClassicRide()
        {
            if(!IsZoneLoaded||selected is not {} route||owner.Roster.OwnedRide(AccountId,WorldNumber,route) is not {} ride)return Array.Empty<FiestaPacket>();
            return new[]{ZoneClassicRideCodec.On(ride.Handle),ZoneClassicRideCodec.Hunger(ride.Attributes.Hunger)};
        }
        internal IReadOnlyList<FiestaPacket> InterruptClassicRideCast()=>
            selected is {} route&&owner.Roster.CancelOwnedRideCast(AccountId,WorldNumber,route)?new[]{ZoneClassicRideCodec.Free()}:Array.Empty<FiestaPacket>();
        public bool TryHandleRideFeed(FiestaPacket packet,ZoneInventorySettings settings,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded||selected is not {} route||packet.Opcode!=0x2044||packet.Payload.Length!=1)return false;
            var change=owner.Roster.FeedOwnedRide(AccountId,WorldNumber,route,packet.Payload.Span[0]);
            reply=change.Kind==ClassicRideChangeKind.Error?new[]{ZoneInventoryCodec.Ack(0x2045,change.Code)}:ProjectRideChange(change,settings);
            return true;
        }
        private IReadOnlyList<FiestaPacket> ProjectRideChange(ClassicRideChange change,ZoneInventorySettings settings)
        {
            var result=new List<FiestaPacket>();
            switch(change.Kind)
            {
                case ClassicRideChangeKind.Error:result.Add(ZoneInventoryCodec.Ack(0x2041,change.Code));break;
                case ClassicRideChangeKind.Casting:result.Add(ZoneClassicRideCodec.Cast(change.Code));break;
                case ClassicRideChangeKind.Cancelled:result.Add(ZoneClassicRideCodec.Free());break;
                case ClassicRideChangeKind.Mounted:
                    stance=1;result.Add(ZoneClassicRideCodec.On(change.Handle));result.Add(ZoneClassicRideCodec.Free());break;
                case ClassicRideChangeKind.Dismounted:stance=1;result.Add(ZoneClassicRideCodec.Off());break;
                case ClassicRideChangeKind.Expired:
                    if(change.Handle!=ushort.MaxValue){stance=1;result.Add(ZoneClassicRideCodec.Off());}
                    else if(change.Code==1)result.Add(ZoneClassicRideCodec.Free());break;
            }
            foreach(var delta in change.Deltas??Array.Empty<ClassicRideCellDelta>())
            {
                var address=new ZoneItemAddress(9,delta.Slot);
                result.Add(ZoneInventoryCodec.Cell(address,address,delta.Cell,settings.Attributes)??throw new InvalidDataException("Invalid riding delta"));
            }
            if(change.Kind is ClassicRideChangeKind.Mounted or ClassicRideChangeKind.Hunger or ClassicRideChangeKind.Fed)
                result.Add(ZoneClassicRideCodec.Hunger(change.Hunger));
            if(change.Kind is ClassicRideChangeKind.Mounted or ClassicRideChangeKind.Dismounted or ClassicRideChangeKind.Hunger or ClassicRideChangeKind.Fed or ClassicRideChangeKind.Expired)
                if(ZoneMovementSpeed() is {} speed&&ProjectMovementSpeed(speed) is {} speedPacket)result.Add(speedPacket);
            return result.AsReadOnly();
        }

        // NA2016 ACT: the client requests a stance, never a death/mount/rest state.
        // Keep existing P1 attack eligibility unchanged until real-client validation.
        public bool TryHandleJumpCommand(FiestaPacket packet,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded||selected is not CombatRoute route||packet.Opcode!=0x2024||!packet.Payload.IsEmpty)
                return false;
            // Zone.c sp_NC_ACT_JUMP_CMD allows mode bits 0x46. P1 implements
            // normal/combat stance only; invalid/dead modes are silent refusals.
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            if(stance is not (1 or 2)||state is null||state.Value.State.Hp<=0||!state.Value.State.Eligible)
                return true;
            var body=new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(body,Handle);
            reply=new[]{new FiestaPacket(0x2025,body)};
            return true;
        }

        // Original Zone.c uses ActionViewInfo; 2020 is one byte and 2022
        // is the action byte plus a two-byte frame. Server owns the handle.
        public bool TryHandleEmoteCommand(FiestaPacket packet,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded||selected is not CombatRoute route||
                packet.Opcode is not (0x2020 or 0x2022)||
                packet.Payload.Length!=(packet.Opcode==0x2020?1:3))return false;
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            var view=owner.actionViewCatalog;
            byte action=packet.Payload.Span[0];
            if(stance is not (1 or 2)||state is null||state.Value.State.Hp<=0||!state.Value.State.Eligible||
                view is null||!(packet.Opcode==0x2020?view.CanStart(action):view.Contains(action)))return true;
            var body=new byte[2+packet.Payload.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(body,Handle);
            packet.Payload.Span.CopyTo(body.AsSpan(2));
            reply=new[]{new FiestaPacket((ushort)(packet.Opcode+1),body)};
            return true;
        }

        public bool TryHandleStanceCommand(FiestaPacket packet, out IReadOnlyList<FiestaPacket> reply)
        {
            reply = Array.Empty<FiestaPacket>();
            if (!IsZoneLoaded || selected is not CombatRoute route ||
                packet.Opcode != 0x2008 || packet.Payload.Length != 1) return false;
            byte requested = packet.Payload.Span[0];
            var state = owner.Roster.CaptureOwned(AccountId, WorldNumber, route);
            // Semantic refusal is silent in the reference; do not terminate a loaded peer.
            if (requested is not (1 or 2) || state is null || state.Value.State.Hp <= 0 || state.Value.RideHandle.HasValue) return true;
            bool stop = requested == 1 && normalAttackActive;
            stance = requested;
            if (stance == 1) normalAttackActive = false;
            var body = new byte[3];
            BinaryPrimitives.WriteUInt16LittleEndian(body, Handle);
            body[2] = stance;
            var mode = new FiestaPacket(0x2009, body);
            var cancelRide=InterruptClassicRideCast();
            reply = cancelRide.Concat(stop
                ? new[] { ZoneNormalAttackCodec.EncodeStop(Handle), mode }
                : new[] { mode }).ToArray();
            return true;
        }

        // NA2016 candidate: dispatch the existing immediate single-target skill domain
        // only for a loaded owned character. Refusals are normal gameplay responses.
        public bool TryHandleObjectSkillCommand(FiestaPacket packet, int radius, int nowTenths,
            out IReadOnlyList<FiestaPacket> reply,bool moving=false)
        {
            LastSkillObservation=null;
            reply = Array.Empty<FiestaPacket>();
            if (!IsZoneLoaded || selected is not CombatRoute route || radius <= 0 ||
                nowTenths < 0 || !ZoneMagicSkillCodec.TryReadRequest(packet, out var request))
                return false;
            if (HasPendingSkill || pendingScroll is not null)
            {
                reply=new[]{ZoneMagicSkillCodec.EncodeCastFailure(0xFC8)};
                return true;
            }
            if(owner.Roster.IsFieldSkill(request.SkillId)){reply=new[]{ZoneMagicSkillCodec.EncodeCastFailure(0xFCD)};return true;}
            int mobId=0;CombatRoute? supportTarget=null;
            if(owner.Roster.IsSupportSkill(request.SkillId))
            {
                if(request.TargetHandle==Handle)supportTarget=route;
                else
                {
                    var peer=owner.active.Values.SingleOrDefault(p=>p.WorldNumber==WorldNumber&&p.IsZoneLoaded&&
                        p.selected is {} target&&target.MapId==route.MapId&&target.Identity.Handle==request.TargetHandle);
                    if(peer?.selected is {} target&&CanObservePeer(target,radius)&&peer.CanObservePeer(route,radius))
                        supportTarget=target;
                }
                if(supportTarget is null){reply=new[]{ZoneMagicSkillCodec.EncodeCastFailure(0xFCB)};return true;}
            }
            else if(ResolveVisibleMob(request.TargetHandle,radius) is int visibleMob)mobId=visibleMob;
            else {reply=new[]{ZoneMagicSkillCodec.EncodeCastFailure(0xFCB)};return true;}
            var before = owner.Roster.CaptureOwned(AccountId, WorldNumber, route);
            var result = owner.Roster.CastOwnedSkill(AccountId, WorldNumber, route,
                request.SkillId, mobId, nowTenths,moving,supportTarget,radius,VisibleRecipients);
            LastSkillObservation=result.Observation;
            IEnumerable<CombatRoute> VisibleRecipients()
            {
                var visible=CapturePlayerSight(radius).Select(p=>p.Route).ToHashSet();
                foreach(var peer in owner.active.Values)
                    if(peer!=this&&peer.WorldNumber==WorldNumber&&peer.IsZoneLoaded&&peer.selected is {} other&&
                        other.MapId==route.MapId&&visible.Contains(other)&&playerSightProjection.HasPeer(other)&&
                        peer.CanObservePeer(route,radius))yield return other;
            }
            if(result.Outcome==Outcome.Ok && result.Hit is null)
            {
                pendingSkillRequest=request;
                skillSequence=skillSequence==ushort.MaxValue ? (ushort)1 : (ushort)(skillSequence+1);
                normalAttackActive=false;
                reply=result.SkillLaunched
                    ? new[]{ZoneMagicSkillCodec.EncodeStart(request,skillSequence),ZoneMagicSkillCodec.EncodeBlast(Handle,request.SkillId,skillSequence)}
                    : new[]{ZoneMagicSkillCodec.EncodeStart(request,skillSequence)};
                return true;
            }
            if (result.Outcome != Outcome.Ok || result.Hit is not PlayerHitResult hit)
            {
                // Invalid currently merges several causes (unknown skill, SP, equipment);
                // use the documented generic cast failure rather than mislabeling a refusal.
                ushort error = result.Outcome switch
                {
                    Outcome.Cooldown => 0xFC8,
                    Outcome.OutOfRange => 0xFCA,
                    Outcome.Missing => 0xFCB,
                    _ => 0xFCD
                };
                reply = Array.AsReadOnly(new[] { ZoneMagicSkillCodec.EncodeCastFailure(error) });
                return true;
            }
            if(result.MoreSkillImpacts)pendingSkillRequest=request;
            reply=BuildSkillResult(route,request,before,hit,true,result.SkillLaunched);
            return true;
        }

        public bool TryHandleFieldSkillCommand(FiestaPacket packet,int radius,int nowTenths,
            out IReadOnlyList<FiestaPacket> reply,bool moving=false)
        {
            LastSkillObservation=null;
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded||selected is not CombatRoute route||radius<=0||nowTenths<0||
                !ZoneMagicSkillCodec.TryReadFieldRequest(packet,out var request))return false;
            if(HasPendingSkill||pendingScroll is not null)
            {reply=new[]{ZoneMagicSkillCodec.EncodeCastFailure(0xFC8)};return true;}
            if(!owner.Roster.IsFieldSkill(request.SkillId)||request.X>1_000_000||request.Y>1_000_000)
            {reply=new[]{ZoneMagicSkillCodec.EncodeCastFailure(0xFCD)};return true;}
            var before=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            var result=owner.Roster.CastOwnedSkill(AccountId,WorldNumber,route,request.SkillId,0,nowTenths,
                moving,sightRadius:radius,fieldCenter:new((int)request.X,(int)request.Y),
                fieldTargets:id=>advertisedMobs.ContainsKey(id));
            LastSkillObservation=result.Observation;
            if(result.Outcome!=Outcome.Ok)
            {
                ushort error=result.Outcome switch
                {
                    Outcome.Cooldown=>0xFC8,Outcome.OutOfRange=>0xFCA,Outcome.Missing=>0xFCB,_=>0xFCD
                };
                reply=new[]{ZoneMagicSkillCodec.EncodeCastFailure(error)};return true;
            }
            skillSequence=skillSequence==ushort.MaxValue?(ushort)1:(ushort)(skillSequence+1);
            normalAttackActive=false;
            var packets=new List<FiestaPacket>{ZoneMagicSkillCodec.EncodeFieldStart(request,skillSequence)};
            if(result.SkillLaunched)packets.Add(ZoneMagicSkillCodec.EncodeBlast(Handle,request.SkillId,skillSequence));
            if(result.FieldHits is {} hits)packets.AddRange(BuildFieldSkillResult(route,before,hits));
            else pendingFieldSkillRequest=request;
            reply=packets.AsReadOnly();return true;
        }

        public IReadOnlyList<FiestaPacket> TickObjectSkill(int nowTenths)
        {
            LastSkillObservation=null;
            if(pendingFieldSkillRequest is {} fieldRequest&&selected is CombatRoute fieldRoute)
            {
                var fieldBefore=owner.Roster.CaptureOwned(AccountId,WorldNumber,fieldRoute);
                var fieldResult=owner.Roster.CompleteOwnedSkill(AccountId,WorldNumber,fieldRoute,nowTenths);
                if(fieldResult is null)return Array.Empty<FiestaPacket>();
                LastSkillObservation=fieldResult.Value.Observation;
                var packets=new List<FiestaPacket>();
                if(fieldResult.Value.SkillLaunched)packets.Add(ZoneMagicSkillCodec.EncodeBlast(Handle,fieldRequest.SkillId,skillSequence));
                if(fieldResult.Value.Outcome==Outcome.Ok&&fieldResult.Value.FieldHits is null&&fieldResult.Value.SkillLaunched)
                    return packets.AsReadOnly();
                pendingFieldSkillRequest=null;
                if(fieldResult.Value.Outcome==Outcome.Ok&&fieldResult.Value.FieldHits is {} hits)
                    packets.AddRange(BuildFieldSkillResult(fieldRoute,fieldBefore,hits));
                else packets.Add(ZoneMagicSkillCodec.EncodeAbort(Handle));
                return packets.AsReadOnly();
            }
            if(pendingSkillRequest is not ZoneObjectSkillRequest request || selected is not CombatRoute route)
                return Array.Empty<FiestaPacket>();
            var before=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            var result=owner.Roster.CompleteOwnedSkill(AccountId,WorldNumber,route,nowTenths);
            if(result is null) return Array.Empty<FiestaPacket>();
            LastSkillObservation=result.Value.Observation;
            if(result.Value is {Outcome:Outcome.Ok,Hit:null,SkillLaunched:true})
                return new[]{ZoneMagicSkillCodec.EncodeBlast(Handle,request.SkillId,skillSequence)};
            if(!result.Value.MoreSkillImpacts)pendingSkillRequest=null;
            return result.Value.Hit is PlayerHitResult hit ? BuildSkillResult(route,request,before,hit,false,result.Value.SkillLaunched,result.Value.FollowupSkillImpact)
                : result.Value.FollowupSkillImpact?Array.Empty<FiestaPacket>():new[]{ZoneMagicSkillCodec.EncodeAbort(Handle)};
        }

        public bool TryHandleSkillAbort(FiestaPacket packet,out IReadOnlyList<FiestaPacket> reply)
        {
            reply=Array.Empty<FiestaPacket>();
            if(!IsZoneLoaded || selected is not CombatRoute route ||
                packet.Opcode is not (0x2437 or 0x2444) || !packet.Payload.IsEmpty)
                return false;
            if(packet.Opcode==0x2437)
            {
                reply=InterruptUnlaunchedSkill();
                return true;
            }
            // Zone.c 305352–305405, ordinary loaded states only. An
            // already-launched impact is never revoked or charged twice.
            var state=owner.Roster.CaptureOwned(AccountId,WorldNumber,route);
            bool active=state is {} current && current.State.Hp>0 && current.State.Eligible && stance is (1 or 2);
            var result=new List<FiestaPacket>();
            if(active)result.AddRange(InterruptUnlaunchedSkill());
            result.Add(new FiestaPacket(0x2445,new byte[]{active?(byte)0xE8:(byte)0xEA,0x20}));
            reply=result;
            return true;
        }

        // Movement admission interrupts preparation immediately. Waiting for
        // the first rounded XY step can let a cast launch in the meantime.
        // CancelOwnedSkill already preserves an independently launched hit.
        internal IReadOnlyList<FiestaPacket> InterruptUnlaunchedSkill()
        {
            if(!IsZoneLoaded||selected is not CombatRoute route||
                !owner.Roster.CancelOwnedSkill(AccountId,WorldNumber,route))return Array.Empty<FiestaPacket>();
            pendingSkillRequest=null;pendingFieldSkillRequest=null;
            return new[]{ZoneMagicSkillCodec.EncodeAbort(Handle)};
        }

        private IReadOnlyList<FiestaPacket> BuildFieldSkillResult(CombatRoute route,CombatCharacterState? before,
            IReadOnlyList<FieldSkillHit> hits)
        {
            var after=owner.Roster.CaptureOwned(AccountId,WorldNumber,route)
                ??throw new InvalidOperationException("Missing post-field character state");
            var spirit=after.Spirit??throw new InvalidOperationException("Missing post-field SP");
            var packets=new List<FiestaPacket>{ZoneMagicSkillCodec.EncodeCastSuccess(),ZoneMagicSkillCodec.EncodeSpirit((uint)spirit.Current)};
            if(before is {} old&&old.State.Hp>after.State.Hp)
            {
                playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                packets.Add(ZoneMobMotionCodec.Health(after.State.Hp,playerHpOrder));
            }
            var records=new List<ZoneSkillDamageTarget>();
            ushort? rewardHandle=null;
            foreach(var item in hits)
            {
                ushort handle=owner.HandlesFor(route.MapId).Mob(item.MobId)
                    ??throw new InvalidOperationException("Missing field mob handle");
                var hit=item.Hit;
                records.Add(new(handle,hit.HpOrder,hit));
                if(hit.ForcedMotion is {} forced)AppendForcedNotice(packets,handle,forced);
                if(hit.Killed&&selectedTarget==handle)selectedTarget=null;
                if(hit.ExperienceAwarded>0)
                {
                    var xp=new byte[6];
                    BinaryPrimitives.WriteUInt32LittleEndian(xp,(uint)hit.ExperienceAwarded);
                    BinaryPrimitives.WriteUInt16LittleEndian(xp.AsSpan(4),handle);
                    packets.Add(new FiestaPacket(0x240B,xp));rewardHandle=handle;
                }
            }
            if(rewardHandle is ushort source&&before?.ExperienceBand is CharacterExperienceBand oldBand&&
                after.ExperienceBand is CharacterExperienceBand newBand&&newBand.Level>oldBand.Level)
            {
                var character=ListCharacters().Single(c=>c.CharacterId==route.CharacterId);
                var parameters=owner.Roster.CaptureOwnedParameters(AccountId,WorldNumber,route)
                    ??throw new InvalidOperationException("Missing level-up parameter snapshot");
                packets.Add(ZoneMapLoadCodec.EncodeLevelUp(character,parameters,source));
                if(parameters.FreeRemaining is byte remain)packets.Add(new FiestaPacket(0x105B,new[]{remain}));
            }
            packets.Add(records.Count==0?ZoneMagicSkillCodec.EncodeEmptyFieldDamageNa2016(Handle,skillSequence):
                ZoneMagicSkillCodec.EncodeDamageNa2016(Handle,skillSequence,records));
            foreach(var record in records.Where(r=>r.Hit.Killed))
                packets.Add(ZoneNormalAttackCodec.EncodeDeath(Handle,record.Handle));
            return packets.AsReadOnly();
        }

        private IReadOnlyList<FiestaPacket> BuildSkillResult(CombatRoute route,ZoneObjectSkillRequest request,
            CombatCharacterState? before,PlayerHitResult hit,bool includeStart,bool includeBlast,bool followup=false)
        {
            var after = owner.Roster.CaptureOwned(AccountId, WorldNumber, route)
                ?? throw new InvalidOperationException("Missing post-cast character state");
            var spirit = after.Spirit ?? throw new InvalidOperationException("Missing post-cast SP");
            if(includeStart) skillSequence = skillSequence == ushort.MaxValue ? (ushort)1 : (ushort)(skillSequence + 1);
            normalAttackActive = false;
            if (hit.Killed && selectedTarget == request.TargetHandle) selectedTarget = null;
            var packets = new List<FiestaPacket>();
            if(includeStart) packets.Add(ZoneMagicSkillCodec.EncodeStart(request,skillSequence));
            if(includeBlast) packets.Add(ZoneMagicSkillCodec.EncodeBlast(Handle,request.SkillId,skillSequence));
            if(!followup)
            {
                packets.Add(ZoneMagicSkillCodec.EncodeCastSuccess());
                packets.Add(ZoneMagicSkillCodec.EncodeSpirit((uint)spirit.Current));
            }
            if(before is {} old&&old.State.Hp>after.State.Hp)
            {
                playerHpOrder=playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(playerHpOrder+1);
                packets.Add(ZoneMobMotionCodec.Health(after.State.Hp,playerHpOrder));
            }
            if (hit.ExperienceAwarded > 0)
            {
                var xp = new byte[6];
                BinaryPrimitives.WriteUInt32LittleEndian(xp, (uint)hit.ExperienceAwarded);
                BinaryPrimitives.WriteUInt16LittleEndian(xp.AsSpan(4), request.TargetHandle);
                packets.Add(new FiestaPacket(0x240B, xp));
                if (before?.ExperienceBand is CharacterExperienceBand oldBand &&
                    after.ExperienceBand is CharacterExperienceBand newBand && newBand.Level > oldBand.Level)
                {
                    var character = ListCharacters().Single(c => c.CharacterId == route.CharacterId);
                    var parameters = owner.Roster.CaptureOwnedParameters(AccountId, WorldNumber, route)
                        ?? throw new InvalidOperationException("Missing level-up parameter snapshot");
                    packets.Add(ZoneMapLoadCodec.EncodeLevelUp(character, parameters, request.TargetHandle));
                    if(parameters.FreeRemaining is byte remain)
                        packets.Add(new FiestaPacket(0x105B,new[]{remain}));
                }
            }
            // Allocate player HP order from the recipient session, not
            // from the caster or each observer. Public and owner share it.
            if(hit.SupportTarget.HasValue)
            {
                var records=new List<ZoneSkillDamageTarget>();
                FiestaPacket? ownHp=null;
                void Record(PlayerHitResult item)
                {
                    var target=item.SupportTarget??throw new InvalidOperationException("Missing support target");
                    var recipient=owner.active.Values.Single(p=>p.IsZoneLoaded&&p.WorldNumber==WorldNumber&&
                        p.selected is {} active&&active.MapId==route.MapId&&active.Identity==target);
                    recipient.playerHpOrder=recipient.playerHpOrder==ushort.MaxValue?(ushort)1:(ushort)(recipient.playerHpOrder+1);
                    records.Add(new(target.Handle,recipient.playerHpOrder,item with {HpOrder=recipient.playerHpOrder}));
                    if(ReferenceEquals(recipient,this)&&item.IsHealing)
                        ownHp=ZoneMobMotionCodec.Health(item.Health.Hp,recipient.playerHpOrder);
                }
                Record(hit);
                if(hit.AdditionalSupportHits is {} extra)foreach(var other in extra)Record(other);
                packets.Add(ZoneMagicSkillCodec.EncodeDamageNa2016(Handle,skillSequence,records));
                if(ownHp is {} confirmation)packets.Add(confirmation);
            }
            else
            {
                if(hit.ForcedMotion is {} forced)AppendForcedNotice(packets,request.TargetHandle,forced);
                packets.Add(ZoneMagicSkillCodec.EncodeDamageNa2016(Handle, request,skillSequence, hit.HpOrder, hit));
            }
            // Zone.c really-dead mob broadcast (0x244A) applies to skill kills too.
            if(hit.Killed) packets.Add(ZoneNormalAttackCodec.EncodeDeath(Handle,request.TargetHandle));
            return packets.AsReadOnly();
        }

        private void ResetZoneLoad()
        {
            CancelItemDrop();
            CloseMerchant();
            reservedHpStone=reservedSpStone=null;
            pendingScroll=null;
            pendingSkillRequest=null;pendingFieldSkillRequest=null;
            preparedLoad = null;
            advertisedDrops.Clear();
            advertisedMobs.Clear();
            playerSightProjection=new();
            MovementIntent=null;
            movingMobs.Clear();
            forcedMobs.Clear();
            mobSwingIndices.Clear();
            playerHpOrder=0;
            projectedResourceBonus=default;
            deathMenuSent=false;
            lastMobFrame=-1;
            loadSent = false;
            loadCompleted = false;
            selectedTarget = null;
            stance = 1;
            skillSequence = 0;
            attackSequence = damageIndex = 0;
            normalAttackActive = false;
        }

        // Trusted Zone map transfer after its portal/admission policy succeeds.
        // Update the session route only on success so subsequent save uses the new map.
        public Outcome TransferZone(int destinationMapId, PursuitPoint arrival, out CombatRoute? route)
        {
            route = null;
            if (!owner.IsActive(this) || selected is not CombatRoute current)
                return Outcome.Missing;
            var result = owner.Roster.Transfer(AccountId, WorldNumber, current, destinationMapId, arrival, out route);
            if (result == Outcome.Ok)
            {
                selected = route;
                ResetZoneLoad();
            }
            return result;
        }

        // Existing internal test/maintenance path; not a network admission method.
        public Outcome Select(byte slot, out CombatRoute? route)
        {
            route = null;
            if (!owner.IsActive(this) || selected.HasValue || pending is not null) return Outcome.Invalid;
            var result = owner.Roster.Connect(AccountId, WorldNumber, slot, Handle, out route);
            if (result == Outcome.Ok) selected = route;
            return result;
        }

        // 1071 is only the native logout preparation, also used for full exit.
        // Do not infer the destination or disconnect before World confirms 0C18.
        internal void SetLogoutReady(bool ready) => logoutReady = ready;
        internal bool LogoutReady => logoutReady;

        internal Outcome ReturnToLobby()
        {
            if (!IsZoneLoaded || selected is not CombatRoute route) return Outcome.Invalid;
            var result = owner.Roster.Disconnect(AccountId, WorldNumber, route);
            if (result != Outcome.Ok) return result;
            selected = null;
            pending = null;
            tutorialQuestion = null;
            ResetZoneLoad();
            logoutReady = false;
            KqRefresh = new();
            ReturnedToLobby = true;
            return Outcome.Ok;
        }

        internal bool ConsumeLobbyReturn()
        {
            if (!ReturnedToLobby) return false;
            ReturnedToLobby = false;
            return true;
        }

        // Laboratory commands are invoked only by the explicitly authorized host
        // dispatcher. Validate the original item and projection before any grant.
        // Null means success; all other results are fixed diagnostic labels.
        // Never log command text, arguments, item IDs, account IDs or exceptions.
        internal string? LaboratoryItemRejection(ushort itemId, int count, ZoneInventorySettings settings,
            out IReadOnlyList<FiestaPacket> reply)
        {
            reply = Array.Empty<FiestaPacket>();
            if (!IsZoneLoaded || selected is not CombatRoute route) return "CharacterNotLoaded";
            if (settings.Catalog is not { } catalog) return "ItemCatalogUnavailable";
            if (catalog.Find(itemId) is not { } def) return "ItemNotFound";
            if (def.MaxLot is not > 0) return "UnsupportedItemType";
            if (count <= 0 || count > def.MaxLot.Value) return "InvalidCount";
            if (settings.BagCapacity is < 1 or > 1024) return "InventoryUnavailable";
            var inventory = owner.Roster.CaptureOwnedInventory(AccountId, WorldNumber, route);
            if (inventory is null) return "InventoryUnavailable";
            var occupied = inventory.Cells.Where(c => c.Box == 9).Select(c => (int)c.Slot).ToHashSet();
            int slot = Enumerable.Range(0, settings.BagCapacity).FirstOrDefault(i => !occupied.Contains(i), -1);
            if (slot < 0) return "InventoryFull";
            var address = new ZoneItemAddress(9, (ushort)slot);
            var delta = ZoneInventoryCodec.Cell(address, address,
                new CharacterItemCell(9, (ushort)slot, itemId, count){Riding=def.NewRidingAttributes}, settings.Attributes);
            if (delta is null) return "UnsupportedItemType";
            var result = owner.Roster.GrantLaboratoryItem(AccountId, WorldNumber, route,
                itemId, count, catalog, settings.BagCapacity);
            if (result != Outcome.Ok) return result == Outcome.Full ? "InventoryFull" : "GrantRejected";
            reply = new[] { delta };
            return null;
        }

        internal string? LaboratoryLinkRejection(string mapName, PursuitPoint arrival, ZonePortalSettings settings,
            out ZonePortalTransition? transition)
        {
            transition = null;
            if (!IsZoneLoaded || selected is not CombatRoute route) return "CharacterNotLoaded";
            if (arrival.X is < 0 or > 1_000_000 || arrival.Y is < 0 or > 1_000_000) return "InvalidCoordinates";
            var map = settings.Catalog.Maps.SingleOrDefault(m =>
                string.Equals(m.MapName, mapName, StringComparison.OrdinalIgnoreCase));
            if (map is null) return "MapNotFound";
            if (map.Id is < 0 or > ushort.MaxValue) return "UnsupportedMap";
            if (settings.ResolveMapId(mapName) is not int destination ||
                (destination != route.MapId && !settings.CanReloadOnCurrentZone(route.MapId, destination)))
                return "MapNotPrepared";
            var result = owner.Roster.TeleportLaboratory(AccountId, WorldNumber, route,
                destination, arrival, out var next);
            if (result != Outcome.Ok || next is not CombatRoute moved)
                return result == Outcome.Blocked ? "BlockedDestination" : "TransferRejected";
            selected = moved;
            ResetZoneLoad();
            var body = new byte[10];
            BinaryPrimitives.WriteUInt16LittleEndian(body, (ushort)map.Id);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2), (uint)arrival.X);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(6), (uint)arrival.Y);
            transition = new(moved, new FiestaPacket(0x1809, body), false);
            return null;
        }

        // A trusted Zone owner will provide the latest route after map transfers.
        // Until then a stale route or failed save must retain the session, not silently lose progress.
        public Outcome Close()
        {
            if (!owner.IsActive(this)) return Outcome.Missing;
            if (selected is CombatRoute route)
            {
                var result = owner.Roster.Disconnect(AccountId, WorldNumber, route);
                if (result != Outcome.Ok) return result;
                selected = null;
            }
            pending = null;
            tutorialQuestion = null;
            ResetZoneLoad();
            lock(owner.sessionIndexGate) owner.active.TryRemove(AccountId,out _);
            return Outcome.Ok;
        }
    }

    private AccountCharacterRoster Roster => roster;
}
