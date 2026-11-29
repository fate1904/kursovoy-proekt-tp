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
        if(File.Exists(path)) users=JsonSerializer.Deserialize<List<StaffUser>>(File.ReadAllText(path))??throw new InvalidDataException("Не удалось прочитать сотрудников.");
        else
        {
            users=[];var access=new List<string>{"Доступ сотрудников к системе Аэропорт","Сохраните пароли в надёжном месте. Этот файл не публикуется веб-сервером.",""};
            foreach(var role in StaffAccess.Names)
            {
                string password=Convert.ToBase64String(RandomNumberGenerator.GetBytes(15))+"aA!7";
                var user=new StaffUser(role.Key,role.Value,role.Key,"");user=user with{PasswordHash=hasher.HashPassword(user,password)};users.Add(user);
                access.Add($"{role.Value}: {role.Key} / {password}");
            }
            File.WriteAllText(Path.Combine(directory,"initial-access.txt"),string.Join(Environment.NewLine,access));
            File.WriteAllText(path,JsonSerializer.Serialize(users,new JsonSerializerOptions{WriteIndented=true}));
        }
    }
    public StaffUser? Validate(string login,string password)
    {
        var user=users.FirstOrDefault(u=>u.Login.Equals(login.Trim(),StringComparison.OrdinalIgnoreCase));
        return user!=null && hasher.VerifyHashedPassword(user,user.PasswordHash,password)!=PasswordVerificationResult.Failed?user:null;
    }
}
