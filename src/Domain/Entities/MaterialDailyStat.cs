namespace Domain.Entities;

// A day of a material, built from the activity log by a background job (read model, safe to rebuild).
// LocalDate is in the user's time zone. A day with nothing done on the material has no row
public class MaterialDailyStat
{
    public Guid UserId { get; set; }
    public Guid MaterialId { get; set; }
    public Material Material { get; set; } = null!;
    public DateOnly LocalDate { get; set; }

    public int Events { get; set; }
    public int ActiveSeconds { get; set; }
    // Sittings that started this day
    public int Sessions { get; set; }
    public int QuestionsAnswered { get; set; }
    public int QuestionsCorrect { get; set; }
    public int CardsReviewed { get; set; }
    public int CardsRemembered { get; set; }
    public int WordsAdded { get; set; }
    public int WordsLearned { get; set; }
    public int EssaysChecked { get; set; }
    // At the end of the day, 0 to 100
    public double MasteryPercent { get; set; }

    public DateTime UpdatedAt { get; set; }
}
