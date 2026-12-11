using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Domain.Utility.Notification;

namespace Application.Telegram;

// Which reminder of its kind this is for the user: a day for daily ones, a week for weekly ones
public readonly record struct ReminderTurn(Guid UserId, long Number);

// Picks the voice a reminder speaks in. Turns go in rounds of `count`: each voice once per round, in an order
// shuffled per user and kind, and a round never opens with the voice the round before closed with. So the same
// words never come two days (or weeks) running, and nothing has to be stored to know what was said last
public static class TelegramVoice
{
    public static int Pick(ReminderTurn turn, NotificationType type, int count)
    {
        if (count <= 1) return 0;

        var round = Math.DivRem(turn.Number, count, out var place);
        // Two voices can't be shuffled without a repeat at the seam: they take turns
        if (count == 2) return (int)((place + Order(turn.UserId, type, 0, 2)[0]) % 2);

        var order = Order(turn.UserId, type, round, count);
        // Swapping the first two leaves the round's last voice as it is, so the next seam check still holds
        if (order[0] == Order(turn.UserId, type, round - 1, count)[count - 1])
            (order[0], order[1]) = (order[1], order[0]);

        return order[place];
    }

    // The reminder's period key says which day or week it is for, in the user's own time zone. Nudges come
    // several a day: the second they were made in tells them apart
    public static ReminderTurn TurnOf(Guid userId, string? periodKey, DateTime createdAt)
    {
        if (periodKey is { Length: 10 }
            && DateOnly.TryParseExact(periodKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return new ReminderTurn(userId, day.DayNumber);

        if (periodKey is { Length: 8 } && periodKey[4..6] == "-W"
            && int.TryParse(periodKey[..4], CultureInfo.InvariantCulture, out var year) && year is >= 1 and < 9999
            && int.TryParse(periodKey[6..], CultureInfo.InvariantCulture, out var week)
            && week >= 1 && week <= ISOWeek.GetWeeksInYear(year))
            return new ReminderTurn(userId, DateOnly.FromDateTime(ISOWeek.ToDateTime(year, week, DayOfWeek.Monday)).DayNumber / 7);

        return new ReminderTurn(userId, createdAt.Ticks / TimeSpan.TicksPerSecond);
    }

    // A stable shuffle: the same on every server and after a restart, unlike string or Guid hash codes
    private static int[] Order(Guid userId, NotificationType type, long round, int count)
    {
        Span<byte> seed = stackalloc byte[28];
        userId.TryWriteBytes(seed);
        BinaryPrimitives.WriteInt32LittleEndian(seed[16..], (int)type);
        BinaryPrimitives.WriteInt64LittleEndian(seed[20..], round);
        var hash = SHA256.HashData(seed);

        var order = Enumerable.Range(0, count).ToArray();
        for (var i = count - 1; i > 0; i--)
        {
            var j = hash[i % hash.Length] % (i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        return order;
    }
}
