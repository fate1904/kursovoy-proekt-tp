using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
namespace Airport.Web.Security;

public sealed record StaffUser(string Login,string Name,string Role,string PasswordHash);
public sealed class StaffStore
{
    private readonly List<StaffUser> users;
    private readonly PasswordHasher<StaffUser> hasher=new();
    public StaffStore(string directory)
    {
        Directory.CreateDirectory(directory);string path=Path.Combine(directory,"staff.json");
        users=[];var access=new List<string>{"Доступ сотрудников к системе Аэропорт",""};
        foreach(var role in StaffAccess.Names)
        {
            string password=char.ToUpperInvariant(role.Key[0])+role.Key[1..]+"1234";
            var user=new StaffUser(role.Key,role.Value,role.Key,"");
            users.Add(user with{PasswordHash=hasher.HashPassword(user,password)});
            access.Add($"{role.Value}: {role.Key} / {password}");
        }
        File.WriteAllText(Path.Combine(directory,"initial-access.txt"),string.Join(Environment.NewLine,access));
        File.WriteAllText(path,JsonSerializer.Serialize(users,new JsonSerializerOptions{WriteIndented=true}));
    }
    public StaffUser? Validate(string login,string password)
    {
        var user=users.FirstOrDefault(u=>u.Login.Equals(login.Trim(),StringComparison.OrdinalIgnoreCase));
        return user!=null && hasher.VerifyHashedPassword(user,user.PasswordHash,password)!=PasswordVerificationResult.Failed?user:null;
    }
}
