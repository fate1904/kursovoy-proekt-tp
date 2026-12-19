using System.Data;
using System.Text.Json;
using MySqlConnector;

namespace Airport.Core;

// чтение и запись данных аэропорта в связанных таблицах MySQL
public sealed class MySqlRepository(string connectionString) : IAirportRepository
{
    private static readonly ITable[] Tables =
    [
        new Table<AirportInfo>("airports", "name,iata,city", s => s.Airports, r => r.Id,
            r => new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3)),
            r => [r.Name, r.Iata, r.City]),
        new Table<Airline>("airlines", "name,iata", s => s.Airlines, r => r.Id,
            r => new(r.GetInt32(0), r.GetString(1), r.GetString(2)),
            r => [r.Name, r.Iata]),
        new Table<Airplane>("airplanes", "registration,model,capacity,airline_id", s => s.Airplanes, r => r.Id,
            r => new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4)),
            r => [r.Registration, r.Model, r.Capacity, r.AirlineId]),
        new Table<Flight>("flights", "number,airline_id,origin_id,destination_id,airplane_id,departure,arrival,status", s => s.Flights, r => r.Id,
            r => new(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4),
                r.GetInt32(5), r.GetDateTime(6), r.GetDateTime(7), (FlightStatus)r.GetInt32(8)),
            r => [r.Number, r.AirlineId, r.OriginId, r.DestinationId, r.AirplaneId, r.Departure, r.Arrival, (int)r.Status]),
        new Table<Passenger>("passengers", "full_name,passport,contact", s => s.Passengers, r => r.Id,
            r => new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3)),
            r => [r.FullName, r.Passport, r.Contact]),
        new Table<Ticket>("tickets", "number,flight_id,passenger_id,seat,service_class,status", s => s.Tickets, r => r.Id,
            r => new(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3),
                r.GetInt32(4), (ServiceClass)r.GetInt32(5), (TicketStatus)r.GetInt32(6)),
            r => [r.Number, r.FlightId, r.PassengerId, r.Seat, (int)r.Class, (int)r.Status]),
        new Table<FlightRegistration>("registrations", "ticket_id,registered_at,boarding_pass,baggage_weight,baggage_count,baggage_tags",
            s => s.Registrations, r => r.Id,
            r => new(r.GetInt32(0), r.GetInt32(1), r.GetDateTime(2), r.GetString(3), r.GetDecimal(4), r.GetInt32(5),
                r.IsDBNull(6) ? null : JsonSerializer.Deserialize<string[]>(r.GetString(6))),
            r => [r.TicketId, r.RegisteredAt, r.BoardingPass, r.BaggageWeight, r.BaggageCount,
                r.BaggageTags is null ? null : JsonSerializer.Serialize(r.BaggageTags)]),
        new Table<Maintenance>("maintenance", "airplane_id,starts_at,ends_at,type,status", s => s.Maintenance, r => r.Id,
            r => new(r.GetInt32(0), r.GetInt32(1), r.GetDateTime(2), r.GetDateTime(3), r.GetString(4),
                (MaintenanceStatus)r.GetInt32(5)),
            r => [r.AirplaneId, r.Start, r.End, r.Type, (int)r.Status]),
    ];

    // все запросы страницы выполняются на одном согласованном снимке данных
    public AirportState Read()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.RepeatableRead);
        var state = Read(connection, transaction, lockForUpdate: false);
        transaction.Commit();
        return state;
    }

    // блокировка строки с номером записи защищает от одновременной продажи одного кресла
    public T Update<T>(Func<AirportState, T> change)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.RepeatableRead);
        var state = Read(connection, transaction, lockForUpdate: true);
        var before = new AirportState();
        foreach (var table in Tables)
            table.Copy(state, before);
        var result = change(state);
        Store(connection, transaction, before, state);
        transaction.Commit();
        return result;
    }

    private MySqlConnection Open()
    {
        var connection = new MySqlConnection(connectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static AirportState Read(MySqlConnection connection, MySqlTransaction transaction, bool lockForUpdate)
    {
        string sql = "SELECT next_id FROM airport_metadata WHERE id = 1";
        if (lockForUpdate)
            sql += " FOR UPDATE";
        using var command = new MySqlCommand(sql, connection, transaction);
        var state = new AirportState { NextId = Convert.ToInt32(command.ExecuteScalar()) };
        foreach (var table in Tables)
            table.Read(connection, transaction, state);
        return state;
    }

    private static void Store(MySqlConnection connection, MySqlTransaction transaction, AirportState before, AirportState state)
    {
        // удаление зависимых записей и сохранение родительских записей первыми при записи
        foreach (var table in Tables.Reverse())
            table.DeleteRemoved(connection, transaction, before, state);
        foreach (var table in Tables)
            table.WriteChanged(connection, transaction, before, state);

        using var command = new MySqlCommand(
            "UPDATE airport_metadata SET next_id = @next WHERE id = 1", connection, transaction);
        command.Parameters.AddWithValue("@next", state.NextId);
        command.ExecuteNonQuery();
    }

    private interface ITable
    {
        void Read(MySqlConnection connection, MySqlTransaction transaction, AirportState state);
        void Copy(AirportState source, AirportState target);
        void DeleteRemoved(MySqlConnection connection, MySqlTransaction transaction, AirportState before, AirportState state);
        void WriteChanged(MySqlConnection connection, MySqlTransaction transaction, AirportState before, AirportState state);
    }

    private sealed class Table<T>(string name, string columns, Func<AirportState, List<T>> rows, Func<T, int> id,
        Func<MySqlDataReader, T> fromSql, Func<T, object?[]> values) : ITable where T : class
    {
        public void Read(MySqlConnection connection, MySqlTransaction transaction, AirportState state)
        {
            using var command = new MySqlCommand($"SELECT id,{columns} FROM {name} ORDER BY id", connection, transaction);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                rows(state).Add(fromSql(reader));
        }

        public void Copy(AirportState source, AirportState target) => rows(target).AddRange(rows(source));

        public void DeleteRemoved(MySqlConnection connection, MySqlTransaction transaction, AirportState before, AirportState state)
        {
            var remaining = rows(state).Select(id).ToHashSet();
            foreach (var key in rows(before).Select(id).Where(key => !remaining.Contains(key)))
            {
                using var command = new MySqlCommand($"DELETE FROM {name} WHERE id = @id", connection, transaction);
                command.Parameters.AddWithValue("@id", key);
                command.ExecuteNonQuery();
            }
        }

        public void WriteChanged(MySqlConnection connection, MySqlTransaction transaction, AirportState before, AirportState state)
        {
            var previous = rows(before).ToDictionary(id);
            var fields = columns.Split(',');
            var parameters = fields.Select((_, index) => $"@p{index}").ToArray();
            string insert = $"INSERT INTO {name} (id,{columns}) VALUES (@id,{string.Join(",", parameters)})";
            string update = $"UPDATE {name} SET {string.Join(",", fields.Zip(parameters, (field, param) => field + "=" + param))} WHERE id = @id";

            foreach (var row in rows(state))
            {
                int key = id(row);
                bool exists = previous.TryGetValue(key, out var saved);
                if (exists && EqualityComparer<T>.Default.Equals(row, saved))
                    continue;

                using var command = new MySqlCommand(exists ? update : insert, connection, transaction);
                command.Parameters.AddWithValue("@id", key);
                var arguments = values(row);
                for (int i = 0; i < arguments.Length; i++)
                    command.Parameters.AddWithValue(parameters[i], arguments[i] ?? DBNull.Value);
                command.ExecuteNonQuery();
            }
        }
    }
}
