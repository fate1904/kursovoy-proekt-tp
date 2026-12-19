namespace Airport.Core;

public interface IAirportRepository
{
    AirportState Read();
    T Update<T>(Func<AirportState, T> change);
}
