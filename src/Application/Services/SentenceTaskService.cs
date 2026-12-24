using Application.DTOs.SentenceDrill;
using Application.Essays;
using Application.Interfaces;
using Application.Languages;
using Application.SentenceDrills;
using Domain.Utility.SentenceDrill;

namespace Application.Services;

public interface ISentenceTaskService
{
    // One task of the kind asked for; null when it cannot be issued now (no study language, or no words to use)
    Task<SentenceTaskDto?> NextAsync(SentenceTaskType type, string? language, string? ruleCode);
}

// Gives the learner something to write, with no AI: a word they are studying, a grammar rule from the taxonomy,
// or an everyday situation chosen for their level. Only the later check of what they wrote costs a unit
public class SentenceTaskService : ISentenceTaskService
{
    private const int WordCandidates = 25;

    private readonly ISentenceDrillRepository _drills;
    private readonly ILanguageLevels _levels;
    private readonly IUserProfileRepository _profiles;
    private readonly IUserContext _user;
    private readonly TimeProvider _time;

    public SentenceTaskService(
        ISentenceDrillRepository drills,
        ILanguageLevels levels,
        IUserProfileRepository profiles,
        IUserContext user,
        TimeProvider? time = null)
    {
        _drills = drills;
        _levels = levels;
        _profiles = profiles;
        _user = user;
        _time = time ?? TimeProvider.System;
    }

    public async Task<SentenceTaskDto?> NextAsync(SentenceTaskType type, string? language, string? ruleCode)
    {
        var userId = _user.UserId;
        var profile = await _profiles.GetAsync(userId);

        // The language to practise: the one asked for, else the profile's study language. A language without rules
        // of its own ("other") can't be drilled
        var code = language is { Length: > 0 } ? LanguageCodes.Normalize(language) : EssayLanguages.FromName(profile?.StudyLanguage);
        if (!EssayLanguages.IsKnown(code)) return null;

        var name = EssayLanguages.Name(code)!;
        var level = (await _levels.GetAsync(userId, code!))?.Level;
        var site = profile?.InterfaceLanguage;

        switch (type)
        {
            case SentenceTaskType.Word:
                var words = await _drills.GetWordCandidatesAsync(userId, code!, _time.GetUtcNow().UtcDateTime, WordCandidates);
                if (words.Count == 0) return null;
                var entry = words[Random.Shared.Next(words.Count)];
                return new SentenceTaskDto
                {
                    TaskType = type, Language = code!, LanguageName = name, Level = level,
                    Word = Fold(entry.Term, entry.Article), Translation = entry.Translation,
                };

            case SentenceTaskType.Rule:
                var rules = RuleTaxonomy.For(code);
                var chosen = ruleCode is { Length: > 0 } && RuleTaxonomy.Normalize(code, ruleCode) is { } code2 && code2 != RuleTaxonomy.Other
                    ? code2
                    : rules[Random.Shared.Next(rules.Count)].Code;
                return new SentenceTaskDto { TaskType = type, Language = code!, LanguageName = name, Level = level, RuleCode = chosen };

            default:
                var set = SentenceSituations.For(SentenceSituations.BandOf(level));
                var situation = set[Random.Shared.Next(set.Count)];
                return new SentenceTaskDto
                {
                    TaskType = SentenceTaskType.Situation, Language = code!, LanguageName = name, Level = level,
                    SituationKey = situation.Key, Prompt = SentenceSituations.Localized(situation, site),
                };
        }
    }

    // An article is shown with the word (German "der Hund"), unless the term already carries it
    private static string Fold(string term, string? article) =>
        article is { Length: > 0 } && !term.StartsWith($"{article} ", StringComparison.OrdinalIgnoreCase)
            ? $"{article} {term}"
            : term;
}
