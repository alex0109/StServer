namespace Application.DTOs.Stuart;

public class StuartStateDto
{
    // The chat is switched on and its model is configured
    public bool Available { get; init; }
    public DateTime? BlockedUntil { get; init; }
    public DateTime? CooldownUntil { get; init; }
    public int MaxInputChars { get; init; }
    // Stuart may invite the user to study now and then
    public bool Initiatives { get; init; }
}

public class StuartStartDto
{
    // The browser's time zone, used when the profile has none (crisis lines and the date)
    public string? TimeZone { get; init; }
    // Opened from Stuart's invitation: the conversation goes on from it
    public bool Initiative { get; init; }
}

public class StuartConversationDto
{
    public Guid Id { get; init; }
    public int MaxTurns { get; init; }
    public int MaxInputChars { get; init; }
    public int ExpiresAfterMinutes { get; init; }
}

public class StuartMessageDto
{
    public string Text { get; init; } = "";
    // The material picked in the chat; its text goes to the model once, when it changes
    public Guid? MaterialId { get; init; }
}

public class StuartAddWordDto
{
    public Guid MaterialId { get; init; }
    // None: the material's "Words" dictionary, made when it has none
    public Guid? DictionaryId { get; init; }
    // The user's corrections; empty keeps the card's words
    public string? Word { get; init; }
    public string? Translation { get; init; }
}

public class StuartWordAddedDto
{
    public Guid DictionaryId { get; init; }
    public string DictionaryTitle { get; init; } = "";
    public Guid EntryId { get; init; }
    // The word was there already; nothing new was added
    public bool Already { get; init; }
}

public class StuartInitiativeRequestDto
{
    public string? TimeZone { get; init; }
}

// Stuart's invitation of the day. The words are the client's own templates; only the counts come from here
public class StuartInitiativeDto
{
    // "due": reviews are waiting; "hello": just asking how the user is
    public string Opener { get; init; } = "hello";
    public int Due { get; init; }
    public string? Material { get; init; }
}

public class StuartInitiativeAnswerDto
{
    public bool Accepted { get; init; }
}

public class StuartSettingsDto
{
    public bool Initiatives { get; init; }
}
