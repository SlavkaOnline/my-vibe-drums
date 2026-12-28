using System.Text.Json;
using Drums.App;
using Drums.Core;
using Drums.TestKit;

namespace Drums.IntegrationTests;

public sealed class WebPracticeTests
{
    private const string Beat = "grid: 8\n[1-2]\nHH | x-x- x-x- |\nSD | --x- --x- |\nBD | x--- x--- |";
    private readonly ManualClock _clock = new();

    [Fact]
    public async Task Lists_lessons_and_broken_files()
    {
        await using var stand = new WebStand(_clock, WebStand.Lesson(Beat));
        stand.Lessons.Entries = stand.Lessons.Entries.Add(new BrokenLesson("/папка/bad.drum", [new LessonError(3, "нет темпа")]));
        await stand.StartAsync();
        using var page = await WebPage.OpenAsync(stand);
        await page.WaitAsync(() => page.Has("lessons"), "уроки");

        var lesson = page["lessons"].GetProperty("lessons")[0];
        Assert.Equal(("t", "Урок t", 60, 2), (Text(lesson, "id"), Text(lesson, "title"), lesson.GetProperty("tempo").GetInt32(), lesson.GetProperty("bars").GetInt32()));
        var broken = page["lessons"].GetProperty("broken")[0];
        Assert.Equal(("bad.drum", "строка 3: нет темпа"), (Text(broken, "file"), Text(broken, "reason")));
    }

    [Fact]
    public async Task Opened_lesson_waits_for_a_command()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await OpenLessonAsync(stand);

        Assert.True(page.Is("ready"));
        Assert.Empty(stand.Inputs.Connected);
        var bar = page["score"].GetProperty("bars")[0];
        Assert.Equal(4, bar.GetProperty("hands").GetProperty("chords").GetArrayLength());
        Assert.Equal(2, bar.GetProperty("feet").GetProperty("chords").GetArrayLength());
    }

    [Fact]
    public async Task Missing_lesson_and_broken_settings_are_explained_in_the_list()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await WebPage.OpenAsync(stand);
        await page.SendAsync(new { kind = "open", id = "другой" });
        await page.WaitAsync(() => page.Has("lessons") && page["lessons"].GetProperty("problem").ValueKind is JsonValueKind.String, "причина");
        Assert.Contains("больше нет", Text(page["lessons"], "problem"));

        stand.Store.Current = new SettingsBroken("settings.json", "лишняя запятая");
        await page.SendAsync(new { kind = "open", id = "t" });
        await page.WaitAsync(() => Text(page["lessons"], "problem")!.Contains("лишняя запятая"), "причина");
    }

    [Fact]
    public async Task Pause_from_two_devices_leaves_the_lesson_paused()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var pad = await OpenLessonAsync(stand);
        using var phone = await WebPage.OpenAsync(stand);
        await pad.SendAsync("start");
        await phone.WaitStageAsync("counting");

        await Task.WhenAll(pad.SendAsync("pause"), phone.SendAsync("pause"));
        await SettledAsync(pad);
        await SettledAsync(phone);
        Assert.True(pad.Is("paused") && phone.Is("paused"));

        await pad.SendAsync("resume");
        await pad.SendAsync("resume");
        await phone.WaitStageAsync("counting");
        await SettledAsync(pad);
        Assert.True(pad.Is("counting"));
    }

    /// <summary>Команда, которая сейчас не имеет смысла, ничего не меняет.</summary>
    [Theory]
    [InlineData("ready", "pause", "resume", "stop", "repeatWorst", "whole", "closeOutcome", "выдумка")]
    [InlineData("counting", "start", "resume", "close", "repeatWorst", "whole", "closeOutcome")]
    [InlineData("paused", "start", "pause", "close", "repeatWorst", "whole", "closeOutcome")]
    [InlineData("finished", "pause", "resume", "stop", "repeatWorst", "whole", "closeOutcome")]
    public async Task Command_out_of_place_changes_nothing(string stage, params string[] kinds)
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await OpenLessonAsync(stand);
        string[] way = stage switch { "counting" => ["start"], "paused" => ["start", "pause"], "finished" => ["start", "stop"], _ => [] };
        foreach (var step in way)
        {
            await page.SendAsync(step);
        }

        await page.WaitStageAsync(stage);
        await SettledAsync(page);
        var before = page.State.GetRawText();

        foreach (var kind in kinds)
        {
            await page.SendAsync(kind);
        }

        await SettledAsync(page);
        Assert.Equal(before, page.State.GetRawText());
        Assert.False(page.Has("lessons") && page["lessons"].GetProperty("problem").ValueKind is JsonValueKind.String);
    }

    [Fact]
    public async Task Playing_lesson_is_not_replaced_by_another_device()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat), WebStand.Lesson(Beat, id: "другой")).StartAsync();
        using var page = await OpenLessonAsync(stand);
        await page.SendAsync("start");
        await page.WaitStageAsync("counting");
        using var phone = await WebPage.OpenAsync(stand);
        await phone.SendAsync(new { kind = "open", id = "другой" });
        await SettledAsync(phone);

        Assert.Equal("t", Text(phone["score"], "id"));
        Assert.True(phone.Is("counting"));
    }

    [Fact]
    public async Task Tempo_is_set_by_number_and_stays_within_limits()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await OpenLessonAsync(stand);
        await page.SendAsync(new { kind = "tempo", tempo = 65 });
        await page.WaitAsync(() => Tempo() == 65, "темп 65");
        await page.SendAsync(new { kind = "tempo", tempo = 900 });
        await page.WaitAsync(() => Tempo() == 240, "темп 240");

        int Tempo() => page.State.GetProperty("tempo").GetInt32();
    }

    [Fact]
    public async Task Missing_kit_is_explained_and_the_lesson_does_not_start()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        stand.Inputs.Ports = [];
        using var page = await OpenLessonAsync(stand);
        await page.SendAsync("start");
        await page.WaitAsync(() => page.State.GetProperty("note").ValueKind is JsonValueKind.Object, "причина");

        Assert.Contains("не подключена", Text(page.State.GetProperty("note"), "text"));
        Assert.True(page.Is("ready"));
    }

    [Fact]
    public async Task Unplugged_kit_pauses_and_can_be_connected_again()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await OpenLessonAsync(stand);
        await page.SendAsync("start");
        await page.WaitStageAsync("counting");
        stand.Inputs.Connected[^1].Unplug();
        await page.WaitStageAsync("paused");
        Assert.Contains("отключена", Text(page.State.GetProperty("note"), "text"));

        await page.SendAsync("resume");
        await page.WaitStageAsync("counting");
        Assert.Equal(2, stand.Inputs.Connected.Count);
    }

    /// <summary>Один набор ударов напрямую и через сеть: в нём есть точные, ранние, поздние, чужие, лишние удары и пропуски.</summary>
    [Fact]
    public async Task Same_hits_give_the_same_result_with_and_without_the_web()
    {
        var lesson = WebStand.Lesson(Beat);
        (int Ms, int Note)[] hits =
        [
            (0, WebStand.HiHat), (5, WebStand.Kick), (940, WebStand.HiHat), (1010, WebStand.Snare), (2060, WebStand.HiHat), (2100, WebStand.Snare),
            (2500, WebStand.Snare), (4000, WebStand.HiHat), (4000, WebStand.Kick), (5000, WebStand.HiHat), (6000, 99),
        ];

        var clock = new ManualClock();
        var history = new MemoryHistory();
        var inputs = new StubDrumInputs(clock, WebStand.Kit);
        using var desk = new PracticeDesk(clock, inputs, new StubClickOutputs(clock, "NUX DM-310"), new StubModule(), history, TimeProvider.System, WebStand.Settings, lesson);
        desk.Press(PracticeKey.Toggle);
        await HitAsync(clock, inputs, desk.State.Run!.Score.Notes[0].At, hits);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.True(SpinWait.SpinUntil(() => desk.State.Outcome is not null, TimeSpan.FromSeconds(5)));

        await using var stand = await new WebStand(_clock, lesson).StartAsync();
        using var page = await OpenLessonAsync(stand);
        await PlayAsync(stand, page, hits);
        await OutcomeAsync(page);

        var report = desk.State.Outcome!.Report;
        var outcome = page.State.GetProperty("outcome");
        Assert.Equal(report.Summary.SuccessPercent, outcome.GetProperty("success").GetDouble());
        Assert.Equal(report.Summary.RhythmPercent, outcome.GetProperty("rhythm").GetDouble());
        Assert.Equal(PracticeTexts.Mistakes(report.Mistakes), outcome.GetProperty("lines")[1].GetString());
        Assert.Equal(
            report.Bars.Select(bar => (bar.Key + 1, bar.Value.Mistakes)),
            outcome.GetProperty("bars").EnumerateArray().Select(bar => (bar.GetProperty("bar").GetInt32(), bar.GetProperty("mistakes").GetInt32())));
        Assert.Equal(
            PastPractice.Of(history.Records.Single()) with { At = default },
            PastPractice.Of(stand.History.Records.Single()) with { At = default });
        Assert.Equal(
            history.Records[0].Passes[0].Score.Notes.Select(note => note.Result),
            stand.History.Records[0].Passes[0].Score.Notes.Select(note => note.Result));
        var results = page.State.GetProperty("results").GetString()!;
        Assert.All("pelw", letter => Assert.Contains(letter, results));
    }

    [Fact]
    public async Task Weak_bar_is_repeated_and_then_the_whole_lesson_returns()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await OpenLessonAsync(stand);
        await PlayAsync(stand, page, [(0, WebStand.HiHat), (0, WebStand.Kick), (1000, WebStand.HiHat), (1000, WebStand.Snare), (2000, WebStand.HiHat), (2000, WebStand.Kick), (3000, WebStand.HiHat), (3000, WebStand.Snare)]);
        await OutcomeAsync(page);
        Assert.Equal(2, page.State.GetProperty("outcome").GetProperty("worstBar").GetInt32());

        await page.SendAsync("repeatWorst");
        await page.WaitStageAsync("counting");
        Assert.Equal((48, 96, true), (page.State.GetProperty("fromTick").GetInt32(), page.State.GetProperty("toTick").GetInt32(), page.State.GetProperty("repeats").GetBoolean()));

        await page.SendAsync("stop");
        await page.WaitStageAsync("finished");
        await page.SendAsync("whole");
        await page.WaitAsync(() => !page.State.GetProperty("loops").GetBoolean(), "весь урок");
        Assert.Equal(0, page.State.GetProperty("fromTick").GetInt32());
    }

    [Fact]
    public async Task Looped_lesson_goes_on_without_a_count_in()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await OpenLessonAsync(stand);
        await page.SendAsync(new { kind = "loop", on = true });
        await page.WaitAsync(() => page.State.GetProperty("repeats").GetBoolean(), "повтор");
        await PlayAsync(stand, page, [(0, WebStand.HiHat), (0, WebStand.Kick), (8000, WebStand.HiHat), (8000, WebStand.Kick)], isWhole: false);
        await page.WaitAsync(() => Text(page.State, "stageText")!.StartsWith("проход 2", StringComparison.Ordinal), "второй проход");
        Assert.True(page.Is("playing"));

        await page.SendAsync(new { kind = "loop", on = false });
        await SettledAsync(page);
        Assert.True(page.State.GetProperty("repeats").GetBoolean());
        await page.SendAsync("stop");
        await OutcomeAsync(page);
        Assert.Equal(PracticeKind.Loop, PastPractice.Of(stand.History.Records.Single()).Kind);
    }

    [Fact]
    public async Task Unsaved_result_is_shown_with_the_reason()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        stand.History.Broken = "диск полон";
        using var page = await OpenLessonAsync(stand);
        await PlayAsync(stand, page, [(0, WebStand.HiHat)]);
        await OutcomeAsync(page);

        Assert.Equal("диск полон", Text(page.State.GetProperty("outcome"), "historyProblem"));
    }

    [Fact]
    public async Task Short_break_keeps_playing_and_a_long_one_pauses()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson("[1-20]\nSD | x--- ---- ---- ---- |")).StartAsync();
        var page = await OpenLessonAsync(stand);
        await page.SendAsync("start");
        await page.WaitStageAsync("counting");
        _clock.Advance(TimeSpan.FromSeconds(5));
        await page.WaitStageAsync("playing");
        page.Dispose();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(3));
        stand.Inputs.Connected[0].Strike(WebStand.Snare);

        var again = await WebPage.OpenAsync(stand);
        await again.WaitStageAsync("playing");
        await again.WaitAsync(() => again.State.GetProperty("results").GetString()!.Contains('p') || again.State.GetProperty("extras").GetArrayLength() > 0, "удар во время обрыва");
        again.Dispose();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(11));
        await Task.Delay(300, TestContext.Current.CancellationToken);

        using var last = await WebPage.OpenAsync(stand);
        await last.WaitStageAsync("paused");
    }

    [Fact]
    public async Task Device_that_stopped_reading_does_not_delay_the_others()
    {
        await using var stand = await new WebStand(new Drums.Infrastructure.StopwatchClock(), WebStand.Lesson(Beat)).StartAsync();
        using var stuck = await WebPage.OpenAsync(stand, listens: false);
        using var page = await OpenLessonAsync(stand);
        for (var tempo = 40; tempo < 140; tempo++)
        {
            await page.SendAsync(new { kind = "tempo", tempo });
        }

        await page.WaitAsync(() => page.State.GetProperty("tempo").GetInt32() == 139, "последний темп");
    }

    [Fact]
    public async Task Stopping_the_program_saves_what_was_played()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await OpenLessonAsync(stand);
        await PlayAsync(stand, page, [(0, WebStand.HiHat), (0, WebStand.Kick)], isWhole: false);
        await page.WaitAsync(() => page.State.GetProperty("results").GetString()!.Contains('p'), "попадание");

        await stand.StopAsync();

        Assert.False(Assert.Single(stand.History.Records).IsComplete);
        Assert.True(stand.Clicks.Opened.Single().Output.IsClosed);
        Assert.True(stand.Inputs.Connected.Single().Signals.Completion.IsCompleted);
    }

    [Fact]
    public async Task Position_carries_the_time_it_was_true()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        using var page = await OpenLessonAsync(stand);
        await page.SendAsync("start");
        await page.WaitAsync(() => page.Has("position") && page["position"].GetProperty("moves").GetBoolean(), "движение");
        var before = page["position"];
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        await page.WaitAsync(() => page["position"].GetProperty("at").GetDouble() >= 500, "новое место");
        var after = page["position"];

        Assert.Equal(500, after.GetProperty("at").GetDouble() - before.GetProperty("at").GetDouble());
        Assert.Equal(6, after.GetProperty("tick").GetDouble() - before.GetProperty("tick").GetDouble(), tolerance: 0.001);

        await page.SendAsync(new { kind = "ping", at = 12.5 });
        await page.WaitAsync(() => page.Has("pong"), "ответ");
        Assert.Equal((12.5, 500), (page["pong"].GetProperty("echo").GetDouble(), page["pong"].GetProperty("at").GetDouble()));
    }

    private static async Task<WebPage> OpenLessonAsync(WebStand stand)
    {
        var page = await WebPage.OpenAsync(stand);
        await page.SendAsync(new { kind = "open", id = "t" });
        await page.WaitAsync(() => page.Has("score") && page.Has("state"), "урок");
        return page;
    }

    private async Task PlayAsync(WebStand stand, WebPage page, (int Ms, int Note)[] hits, bool isWhole = true)
    {
        await page.SendAsync("start");
        await page.WaitAsync(() => page.Has("position") && page["position"].GetProperty("moves").GetBoolean(), "движение");
        var position = page["position"];
        var ticks = position.GetProperty("startTick").GetInt32() - position.GetProperty("tick").GetDouble();
        var start = TimeSpan.FromMilliseconds(position.GetProperty("at").GetDouble()) + TimeSpan.FromMinutes(ticks / position.GetProperty("tempo").GetInt32() / Lesson.TicksPerQuarter);
        await HitAsync(_clock, stand.Inputs, start, hits);
        if (isWhole)
        {
            _clock.Advance(TimeSpan.FromSeconds(10));
        }
    }

    private static async Task HitAsync(ManualClock clock, StubDrumInputs inputs, TimeSpan start, (int Ms, int Note)[] hits)
    {
        foreach (var (ms, note) in hits)
        {
            clock.Advance(start + TimeSpan.FromMilliseconds(ms) - clock.Now);
            inputs.Connected[^1].Strike(note);
            await Task.Delay(30, TestContext.Current.CancellationToken);
        }
    }

    private static Task OutcomeAsync(WebPage page) => page.WaitAsync(() => page.State.GetProperty("outcome").ValueKind is JsonValueKind.Object, "итог");

    /// <summary>Комната разобрала всё отправленное раньше: на пинг она не отвечает, поэтому просто несколько её кадров.</summary>
    private static Task SettledAsync(WebPage page) => Task.Delay(150, TestContext.Current.CancellationToken);

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();
}
