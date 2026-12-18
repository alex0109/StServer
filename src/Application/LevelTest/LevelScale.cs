namespace Application.LevelTest;

// CEFR levels on the test's ability scale. Questions of a level sit at its difficulty; a level's band starts where a
// learner gets about seven in ten of its questions right and ends where the same holds for the next level's
public static class LevelScale
{
    public static readonly string[] Levels = ["A1", "A2", "B1", "B2", "C1", "C2"];

    public static int Index(string? level) => level is null ? -1 : Array.IndexOf(Levels, level);

    // A1 at -2.5 up to C2 at 2.5, one step per level
    public static double Difficulty(string level) => Index(level) - 2.5;

    // The band of level i is [i - 2, i - 1): A1 is everything below -1, C2 everything from 3
    public static double BandStart(int index) => index - 2.0;

    public static int IndexOf(double ability) => Math.Clamp((int)Math.Floor(ability + 2.0), 0, Levels.Length - 1);

    // The level and, in the outer thirds of its band, the neighbour it leans to: "B1" + "B2" is "B1, closer to B2"
    public static (string Level, string? CloserTo) FromAbility(double ability)
    {
        var index = IndexOf(ability);
        var position = ability - BandStart(index);
        string? closer = position switch
        {
            < 1.0 / 3 when index > 0 && position >= 0 => Levels[index - 1],
            >= 2.0 / 3 when index < Levels.Length - 1 && position < 1 => Levels[index + 1],
            _ => null,
        };
        return (Levels[index], closer);
    }

    // How far the ability is from the nearest edge between two levels; the ends of the scale have no edge outside
    public static double DistanceToEdge(double ability)
    {
        var nearest = double.MaxValue;
        for (var index = 1; index < Levels.Length; index++)
            nearest = Math.Min(nearest, Math.Abs(ability - BandStart(index)));
        return nearest;
    }
}
