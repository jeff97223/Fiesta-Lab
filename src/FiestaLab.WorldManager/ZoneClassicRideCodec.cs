using System.Buffers.Binary;
using FiestaLibReloaded.Networking;
namespace FiestaLab.WorldManager;

// Zone.c sp_HorseCast/On/Off/Free/SendHorseHungry and native mode-6 brief.
public static class ZoneClassicRideCodec
{
    private static FiestaPacket Word(ushort opcode,ushort value)
    {var body=new byte[2];BinaryPrimitives.WriteUInt16LittleEndian(body,value);return new(opcode,body);}
    public static FiestaPacket Cast(ushort ms)=>Word(0x2047,ms);
    public static FiestaPacket Free()=>new(0x2048,Array.Empty<byte>());
    public static FiestaPacket On(ushort ride)=>Word(0x203f,ride);
    public static FiestaPacket Off()=>new(0x2042,Array.Empty<byte>());
    public static FiestaPacket Hunger(ushort hunger)=>Word(0x2046,hunger);
    public static FiestaPacket PeerOff(ushort handle)=>Word(0x2043,handle);
    public static FiestaPacket PeerOn(ushort handle,ushort ride)
    {var body=new byte[4];BinaryPrimitives.WriteUInt16LittleEndian(body,handle);BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),ride);return new(0x2040,body);}
}
