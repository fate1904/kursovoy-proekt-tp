using System.Text.Json;
using System.Text.Json.Serialization;

namespace Airport.Core;
// One local application instance. Each operation works on a fresh snapshot.
public sealed class JsonRepository : IAirportRepository
{
    private readonly string path;
    private readonly object gate = new();
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter()
        }
    };
    public JsonRepository(string path) => this.path = Path.GetFullPath(path);
    public AirportState Read()
    {
        lock (gate)
        {
            if (!File.Exists(path))
                return new();
            // Corrupt files must never be silently replaced with an empty database.
            return JsonSerializer.Deserialize<AirportState>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("Файл данных пуст или повреждён.");
        }
    }

    public T Update<T>(Func<AirportState, T> change) => Update(change, archiveOriginal: false);

    public T Update<T>(Func<AirportState, T> change, bool archiveOriginal)
    {
        lock (gate)
        {
            var state = Read();
            var result = change(state);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = path + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, state, Options);
                    stream.Flush(true);
                }

                if (archiveOriginal)
                    File.Copy(path, path + $".before-svo-{Guid.NewGuid():N}.bak");

                File.Move(temporary, path, true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }

            return result;
        }
    }
}
