using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FiestaLab.Login;

namespace FiestaLab.ServerHost;

/// <summary>Operator-owned local account configuration. The legacy fixture
/// remains only when no external account file was requested.</summary>
public static class ConfiguredTestAccounts
{
    private sealed record Entry(long Id,string Name,string Password);
    public static LoginAccountGate Load(string? path)
    {
        Entry[] rows;
        if(string.IsNullOrWhiteSpace(path))
            rows=new[]{new Entry(1,"test","098f6bcd4621d373cade4e832627b4f6")};
        else
            rows=JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(path),
                new JsonSerializerOptions{PropertyNameCaseInsensitive=true,MaxDepth=4})
                ??throw new ArgumentException("Empty account configuration");
        var accounts=new List<RegisteredTestAccount>();
        foreach(var row in rows)
        {
            if(row is null||row.Id<=0||string.IsNullOrEmpty(row.Name)||string.IsNullOrEmpty(row.Password)||
                row.Password.Any(c=>c<0x21||c>0x7e))throw new ArgumentException("Invalid test account");
            byte[] secret=Encoding.ASCII.GetBytes(row.Password);
            try{accounts.Add(new(row.Id,new LocalTestAccount(row.Name,secret)));}
            finally{CryptographicOperations.ZeroMemory(secret);}
        }
        return new LoginAccountGate(accounts);
    }
}
