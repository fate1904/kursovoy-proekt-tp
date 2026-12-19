using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using MySqlConnector;
namespace Airport.Web.Security;

public sealed record StaffUser(string Login,string Name,string Role,string PasswordHash);
public sealed class StaffStore
{
    private readonly List<StaffUser> users;
    private readonly PasswordHasher<StaffUser> hasher=new();
    public StaffStore(string connectionString) : this(LoadStaff(connectionString)) { }

    private StaffStore(List<StaffUser> users) => this.users = users;

    // временные учётные записи для проверок сайта в режиме Testing
    internal static StaffStore CreateForTests(string directory)
    {
        Directory.CreateDirectory(directory);
        var store = new StaffStore([]);
        var access = new List<string> { "Доступ сотрудников к системе Аэропорт", "" };
        foreach (var role in StaffAccess.Names)
        {
            string password=char.ToUpperInvariant(role.Key[0])+role.Key[1..]+"1234";
            var user=new StaffUser(role.Key,role.Value,role.Key,"");
            store.users.Add(user with { PasswordHash = store.hasher.HashPassword(user, password) });
            access.Add($"{role.Value}: {role.Key} / {password}");
        }
        File.WriteAllText(Path.Combine(directory,"initial-access.txt"),string.Join(Environment.NewLine,access));
        File.WriteAllText(Path.Combine(directory, "staff.json"),
            JsonSerializer.Serialize(store.users, new JsonSerializerOptions { WriteIndented = true }));
        return store;
    }

    // чтение существующих учётных записей из mysql
    private static List<StaffUser> LoadStaff(string connectionString)
    {
        using var connection = new MySqlConnection(connectionString);
        connection.Open();
        using var select = new MySqlCommand("SELECT login, name, role, password_hash FROM staff_users", connection);
        using var reader = select.ExecuteReader();
        var stored = new List<StaffUser>();
        while (reader.Read())
            stored.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        return stored;
    }
    public StaffUser? Validate(string login,string password)
    {
        var user=users.FirstOrDefault(u=>u.Login.Equals(login.Trim(),StringComparison.OrdinalIgnoreCase));
        return user!=null && hasher.VerifyHashedPassword(user,user.PasswordHash,password)!=PasswordVerificationResult.Failed?user:null;
    }
}
