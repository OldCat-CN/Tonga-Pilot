namespace TongaPilot.Application.Services;

/// <summary>
/// Tracks the newest online room detail request. A response may update the
/// page only while its request version and room id are still current, so a
/// slow response from a previously selected room cannot overwrite the room
/// the user is viewing now.
/// </summary>
public sealed class OnlineRoomDetailRequestGate
{
    private int _version;
    private int _roomId;

    public int Begin(int roomId)
    {
        if (roomId <= 0)
            throw new ArgumentOutOfRangeException(nameof(roomId));
        Volatile.Write(ref _roomId, roomId);
        return Interlocked.Increment(ref _version);
    }

    public void Cancel() => Interlocked.Increment(ref _version);

    public bool IsCurrent(int version, int roomId) =>
        version == Volatile.Read(ref _version) && roomId == Volatile.Read(ref _roomId);
}
