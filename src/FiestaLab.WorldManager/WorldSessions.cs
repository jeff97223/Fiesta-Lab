using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLab.Login;

namespace FiestaLab.WorldManager;

// One trusted, serial owner. No network listener and no authentication fallback.
public sealed class WorldSessions(WorldTransferStore transfers, AccountCharacterRoster roster, byte worldNumber)
{
    private readonly Dictionary<long, Session> active = new();
    private ushort nextHandle;

    public Session? Open(ReadOnlySpan<byte> ticket, string accountName)
    {
        if (!transfers.TryRedeem(ticket, accountName, worldNumber, out var identity) || identity is null)
            return null;
        if (active.ContainsKey(identity.AccountId) || active.Count >= 128) return null;
        do { nextHandle = nextHandle == ushort.MaxValue ? (ushort)1 : (ushort)(nextHandle + 1); }
        while (active.Values.Any(s => s.Handle == nextHandle));
        var session = new Session(this, identity, nextHandle);
        active.Add(identity.AccountId, session);
        return session;
    }

    private bool IsActive(Session session) =>
        active.TryGetValue(session.AccountId, out var current) && ReferenceEquals(current, session);

    public sealed class Session
    {
        private readonly WorldSessions owner;
        private CombatRoute? selected;
        internal Session(WorldSessions owner, WorldTransferIdentity identity, ushort handle)
        {
            this.owner = owner;
            AccountId = identity.AccountId;
            WorldNumber = identity.WorldNumber;
            Handle = handle;
        }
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
                    Hair = appearance.Hair, HairColor = appearance.HairColor, Face = appearance.Face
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
                new PursuitPoint(start.X, start.Y), start.Hp, appearance, kit);
        }

        public Outcome Select(byte slot, out CombatRoute? route)
        {
            route = null;
            if (!owner.IsActive(this) || selected.HasValue) return Outcome.Invalid;
            var result = owner.Roster.Connect(AccountId, WorldNumber, slot, Handle, out route);
            if (result == Outcome.Ok) selected = route;
            return result;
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
            owner.active.Remove(AccountId);
            return Outcome.Ok;
        }
    }

    private AccountCharacterRoster Roster => roster;
}
