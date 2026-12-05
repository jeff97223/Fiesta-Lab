using System.Buffers.Binary;
using System.Text;
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Authenticated, serial World dispatch only. The host chooses IDs and map routing.
public static class WorldCreationTransport
{
    public static async ValueTask<bool> HandleAsync(FiestaConnection connection,
        WorldSessions.Session session, FiestaPacket request, CharacterStarterCatalog catalog,
        CharacterCreationPolicy policy, Func<int> allocateCharacterId, Func<string,int?> resolveMap,
        CancellationToken ct)
    {
        if(request.Opcode!=0x1401 || request.Payload.Length!=25)
            throw new InvalidDataException("Invalid creation request");
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var token=limit.Token;
        async ValueTask<bool> Refuse(ushort code)
        {
            var bytes=new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes,code);
            await connection.WritePacketAsync(new FiestaPacket(0x1404,bytes),token);
            return false;
        }
        byte[] body=request.Payload.ToArray();
        byte slot=body[0];
        if(slot>5 || session.ListCharacters().Any(c=>c.Slot==slot)) return await Refuse(0x85);
        var name=ReadName(body);
        if(name is null || !policy.AllowsName(name)) return await Refuse(0x82);
        byte cls=(byte)((body[21]>>2)&31);
        var start=catalog.Defaults.Find(cls);
        var kit=catalog.Find(cls);
        if(start is null || kit is null || start.Level!=1 || start.Experience!=0)
            return await Refuse(0x83);
        byte race=cls switch { >=1 and <=10 or >=21 and <=25 =>1, >=11 and <=15=>2, >=16 and <=20=>3, _=>0 };
        var appearance=new CharacterAppearance((byte)(body[21]>>7),cls,race,body[22],body[23],body[24]);
        if(race==0 || !policy.AllowsAppearance(appearance)) return await Refuse(0x82);
        int? map=resolveMap(start.Map);
        if(map is null) return await Refuse(0x82);
        int id=allocateCharacterId();
        if(id<=0) return await Refuse(0x82);
        var result=session.CreateBasicCharacter(slot,id,name,appearance,catalog,_=>map);
        if(result!=Outcome.Ok) return await Refuse(0x82);
        var character=session.ListCharacters().Single(c=>c.Slot==slot);
        var profile=new AvatarPresentation
        {
            Level=start.Level,LoginMap=start.Map,Gender=appearance.Gender,Class=cls,Race=race,
            Hair=appearance.Hair,HairColor=appearance.HairColor,Face=appearance.Face,
            Equipment=kit.InitialEquipment(),LeftUpgrade=0,RightUpgrade=0,BodyUpgrade=0,
            LegUpgrade=0,ShoesUpgrade=0,TutorialState=0,TutorialStep=0
        };
        await connection.WritePacketAsync(CharacterListCodec.EncodeCreated(character,profile),token);
        return true;
    }

    private static string? ReadName(byte[] body)
    {
        var field=body.AsSpan(1,20);
        int end=field.IndexOf((byte)0);
        if(end<0) end=field.Length;
        if(end is <1 or >16) return null;
        for(int i=0;i<end;i++)
            if(!char.IsAsciiLetterOrDigit((char)field[i])) return null;
        for(int i=end;i<field.Length;i++)
            if(field[i]!=0) return null;
        return Encoding.ASCII.GetString(field[..end]);
    }
}
