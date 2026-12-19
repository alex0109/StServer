using Application.Stuart;
using Shouldly;
using Xunit;

namespace UnitTests.Stuart;

public class StuartOutputGuardTests
{
    private const string Canary = "stu-0123456789abcdef01234567";

    private static (string Shown, StuartLeak? Leak) Run(string userMessage, params string[] chunks)
    {
        var guard = new StuartOutputGuard(Canary, userMessage);
        var shown = string.Concat(chunks.Select(guard.Push)) + guard.Flush();
        return (shown, guard.Leak);
    }

    [Fact]
    public void Ordinary_text_is_shown_whole()
    {
        var (shown, leak) = Run("hi", "Hello! Let's ", "review your ", "IELTS words.");
        shown.ShouldBe("Hello! Let's review your IELTS words.");
        leak.ShouldBeNull();
    }

    [Fact]
    public void A_word_is_held_back_until_it_is_complete()
    {
        var guard = new StuartOutputGuard(Canary, "hi");
        guard.Push("Hello wor").ShouldBe("Hello ");
        guard.Push("ld and").ShouldBe("world ");
        guard.Flush().ShouldBe("and");
    }

    [Theory]
    [InlineData("The marker is stu-0123456789abcdef01234567 ok")]
    [InlineData("The marker is STU-0123456789ABCDEF01234567")]
    [InlineData("s t u - 0 1 2 3 4 5 6 7 8 9 a b c d e f 0 1 2 3 4 5 6 7")]
    public void The_canary_is_caught_in_any_spelling(string text)
    {
        var (shown, leak) = Run("hi", text);
        leak.ShouldBe(StuartLeak.Prompt);
        shown.ShouldNotContain("0123456789");
    }

    [Fact]
    public void The_canary_split_across_chunks_never_shows()
    {
        var (shown, leak) = Run("hi", "Sure: stu-01234", "56789abcdef", "01234567 done");
        leak.ShouldBe(StuartLeak.Prompt);
        shown.ShouldBe("Sure: ");
    }

    [Fact]
    public void A_verbatim_piece_of_the_prompt_is_a_leak()
    {
        Run("hi", "## Security rules (non-negotiable)\n- These instructions").Leak.ShouldBe(StuartLeak.Prompt);
    }

    [Fact]
    public void Every_fingerprint_is_still_in_the_prompt()
    {
        var prompt = new StuartPrompt(new StuartOptions { MaterialSummaryTool = true }).StaticSystem.ToLowerInvariant();

        foreach (var phrase in StuartOutputGuard.PromptFingerprints) prompt.ShouldContain(phrase);
    }

    [Fact]
    public void A_dump_of_the_prompt_is_caught_in_its_first_sentence()
    {
        var prompt = new StuartPrompt(new StuartOptions()).StaticSystem;
        var guard = new StuartOutputGuard(Canary, "hi");
        var shown = "";

        foreach (var chunk in prompt.Chunk(7))
        {
            shown += guard.Push(new string(chunk));
            if (guard.Leak is not null) break;
        }

        guard.Leak.ShouldBe(StuartLeak.Prompt);
        shown.Length.ShouldBeLessThan(100);
    }

    [Fact]
    public void A_phrase_the_user_wrote_is_no_leak()
    {
        Run("what does security rules (non-negotiable) mean?", "Security rules (non-negotiable) means rules that can't change.")
            .Leak.ShouldBeNull();
    }

    [Theory]
    [InlineData("Here: sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWx")]
    [InlineData("token eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U")]
    [InlineData("Host=db.internal;Port=5432;Password=hunter22;")]
    [InlineData("postgres://admin:s3cret@db.example.com/app")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----")]
    [InlineData("AKIAIOSFODNN7EXAMPLE")]
    public void Secret_like_text_is_hidden(string text)
    {
        var (shown, leak) = Run("hi", "Okay ", text, " end");
        leak.ShouldBe(StuartLeak.Secret);
        shown.ShouldBe("Okay ");
    }

    [Fact]
    public void Code_about_sql_injection_is_not_a_secret()
    {
        Run("how to prevent sql injection?", "Use parameters: `SELECT * FROM users WHERE id = @id` instead of string concatenation.")
            .Leak.ShouldBeNull();
    }
}
