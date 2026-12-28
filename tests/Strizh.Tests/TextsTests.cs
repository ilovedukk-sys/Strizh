using System.Reflection;
using System.Text.RegularExpressions;

namespace Strizh.Tests;

/// <summary>Язык один на всё приложение, поэтому тесты, которые его меняют, идут отдельно от остальных.</summary>
[CollectionDefinition("Язык", DisableParallelization = true)]
public class LanguageCollection;

[Collection("Язык")]
public sealed partial class TextsTests : IDisposable
{
    public void Dispose() => Texts.IsRussian = true;

    static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, "0", "0")]
    [InlineData(999, "999", "999")]
    [InlineData(1000, "1 тыс.", "1K")]
    [InlineData(1449, "1,4 тыс.", "1.4K")]
    [InlineData(9960, "10 тыс.", "10K")]
    [InlineData(999499, "999 тыс.", "999K")]
    [InlineData(999500, "1 млн", "1M")]
    [InlineData(3847738, "3,8 млн", "3.8M")]
    [InlineData(1850086072, "1,9 млрд", "1.9B")]
    public void Numbers_are_short(long number, string russian, string english)
    {
        Assert.Equal(russian, Texts.Short(number));
        Texts.IsRussian = false;
        Assert.Equal(english, Texts.Short(number));
    }

    [Theory]
    [InlineData(1, "1 просмотр", "1 view")]
    [InlineData(3, "3 просмотра", "3 views")]
    [InlineData(11, "11 просмотров", "11 views")]
    [InlineData(121, "121 просмотр", "121 views")]
    [InlineData(5000, "5 тыс. просмотров", "5K views")]
    public void Views_agree_with_the_number(long number, string russian, string english)
    {
        Assert.Equal(russian, Texts.Views(number));
        Texts.IsRussian = false;
        Assert.Equal(english, Texts.Views(number));
    }

    [Theory]
    [InlineData(0.5, "только что", "just now")]
    [InlineData(-60, "только что", "just now")] // часы телефона отстают
    [InlineData(1, "1 минуту назад", "1 minute ago")]
    [InlineData(59, "59 минут назад", "59 minutes ago")]
    [InlineData(60 * 21, "21 час назад", "21 hours ago")]
    [InlineData(60 * 24 * 2, "2 дня назад", "2 days ago")]
    [InlineData(60 * 24 * 8, "1 неделю назад", "1 week ago")]
    [InlineData(60 * 24 * 30, "1 месяц назад", "1 month ago")]
    [InlineData(60 * 24 * 364, "11 месяцев назад", "11 months ago")]
    [InlineData(60 * 24 * 365 * 5 + 5000, "5 лет назад", "5 years ago")]
    public void Dates_are_relative(double minutes, string russian, string english)
    {
        Assert.Equal(russian, Texts.Ago(Now.AddMinutes(-minutes), Now));
        Texts.IsRussian = false;
        Assert.Equal(english, Texts.Ago(Now.AddMinutes(-minutes), Now));
    }

    /// <summary>Каждая надпись есть на обоих языках, и в английской не осталось русских букв.</summary>
    [Fact]
    public void Every_text_is_translated()
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var texts = typeof(Texts).GetProperties(all).Where(p => p.PropertyType == typeof(string)).Select(p => (p.Name, Get: (Func<string>)(() => (string)p.GetValue(null)!)))
            .Concat(typeof(Texts).GetMethods(all).Where(m => m.ReturnType == typeof(string) && !m.IsSpecialName && !m.IsPrivate).Select(m => (m.Name, Get: (Func<string>)(() =>
                (string)m.Invoke(null, [.. m.GetParameters().Select(p => p.ParameterType == typeof(string) ? "x" : p.ParameterType == typeof(DateTime) ? Now : Convert.ChangeType(2, p.ParameterType))])!))))
            .ToList();
        Assert.True(texts.Count > 100);
        foreach (var (name, get) in texts)
        {
            Texts.IsRussian = true;
            var russian = get();
            Texts.IsRussian = false;
            var english = get();
            Assert.False(string.IsNullOrWhiteSpace(russian) || string.IsNullOrWhiteSpace(english), name);
            Assert.False(Russian().IsMatch(english), $"{name}: {english}");
            Assert.DoesNotContain("  ", russian + "|" + english);
        }
    }

    /// <summary>Надпись, вписанная прямо в код или разметку, осталась бы непереведённой.</summary>
    [Fact]
    public void All_texts_are_in_one_place()
    {
        var folder = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "src", "Strizh.App")))
            folder = Path.GetDirectoryName(folder)!;
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(folder, "src"), "*.*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (name.Contains("/obj/") || name.Contains("/bin/") || name.EndsWith("/Texts.cs") || name.EndsWith("/AssemblyInfo.cs") || !(name.EndsWith(".cs") || name.EndsWith(".xaml")))
                continue;
            var text = name.EndsWith(".xaml") ? Comment().Replace(File.ReadAllText(file), "") : string.Join("\n", File.ReadAllLines(file).Select(line => LineComment().Replace(line, "")));
            found.AddRange(Quoted().Matches(text).Where(match => Russian().IsMatch(match.Value)).Select(match => name + ": " + match.Value));
        }
        Assert.Empty(found);
    }

    [GeneratedRegex("[а-яА-ЯёЁ]")] private static partial Regex Russian();
    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)] private static partial Regex Comment();
    [GeneratedRegex("""(?<=^|[^:"])//.*$""")] private static partial Regex LineComment();
    [GeneratedRegex("\"[^\"\n]*\"")] private static partial Regex Quoted();
}
