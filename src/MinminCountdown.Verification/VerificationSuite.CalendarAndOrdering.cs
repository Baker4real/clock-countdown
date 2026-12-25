using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
{
    private static void VerifyConfirmationCopyUsesChineseCornerQuotes()
    {
        Equal(
            "确定删除「发布检查单」吗？删除后 10 秒内可撤销。",
            ConfirmationCopy.Delete("发布检查单"),
            "删除确认对象名称使用中文直角引号");
        Equal(
            "确定完成「整理周报」吗？完成后将停止后续提醒，并清除该便签在提醒中心的全部条目。",
            ConfirmationCopy.Complete("整理周报"),
            "完成确认对象名称使用中文直角引号");
    }

    private static void VerifyNoteOrdering()
    {
        var notes = new[]
        {
            new NoteRecord("older", "较早日期", "2034-05-05", false, [], NoReminder.Instance),
            new NoteRecord("same-first", "A 先添加", "2034-05-06", false, [], NoReminder.Instance),
            new NoteRecord("done-first", "A 已完成先添加", "2034-05-07", true, [], NoReminder.Instance),
            new NoteRecord("undated", "无日期", null, false, [], NoReminder.Instance),
            new NoteRecord("done-undated", "已完成无日期", null, true, [], NoReminder.Instance),
            new NoteRecord("same-last", "Z 后添加", "2034-05-06", false, [], NoReminder.Instance),
            new NoteRecord("done-last", "Z 已完成后添加", "2034-05-07", true, [], NoReminder.Instance)
        };
        var original = notes.ToArray();
        const string expected = "same-last,same-first,older,undated,done-last,done-first,done-undated";
        Equal(expected, string.Join(",", NoteOrdering.Sort(notes).Select(note => note.Id)), "共享便签排序");
        Equal(true, notes.SequenceEqual(original), "排序不改原始添加顺序或记录");
        notes[1] = notes[1] with { Text = "ZZZ 编辑正文不改变添加顺序" };
        Equal(expected, string.Join(",", NoteOrdering.Sort(notes).Select(note => note.Id)), "正文编辑不改变同日顺序");
    }

    private static void VerifyCountdownOrdering()
    {
        var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 0, 0, TimeSpan.Zero);
        var records = new[]
        {
            new CountdownRecord("exp-late", "较晚到期", nowUtc.AddMinutes(-5), []),
            new CountdownRecord("act-far", "最远目标", nowUtc.AddDays(10), []),
            new CountdownRecord("act-soon", "最近目标", nowUtc.AddHours(1), []),
            new CountdownRecord("exp-early", "较早到期", nowUtc.AddHours(-2), []),
            new CountdownRecord("act-mid", "中间目标", nowUtc.AddDays(3), []),
            new CountdownRecord("act-exact-now", "恰好此刻到期", nowUtc, [])
        };
        var snapshotBefore = records.ToArray();

        // 按截止时间模式：未到期严格在已到期之前，各自按截止时刻升序。
        var byDeadline = CountdownOrdering.Sort(records, CountdownOrderMode.ByDeadline, [], nowUtc);
        SequenceEqual(
            ["act-soon", "act-mid", "act-far", "exp-early", "exp-late", "act-exact-now"],
            byDeadline.Select(static r => r.Id).ToArray(),
            "按截止时间排序硬分区");
        Equal(true, records.SequenceEqual(snapshotBefore), "排序不改变基础数组存储顺序");

        // 自定义模式：已列入的未到期按自定义序（忽略大小写），未列入的未到期按截止时刻附在未到期末尾；
        // 自定义列表中残留的已到期项仍强制落回已到期分区按截止时刻升序。
        var custom = CountdownOrdering.Sort(
            records,
            CountdownOrderMode.Custom,
            ["exp-early", "ACT-FAR", "act-exact-now"],
            nowUtc);
        SequenceEqual(
            ["act-far", "act-soon", "act-mid", "exp-early", "exp-late", "act-exact-now"],
            custom.Select(static r => r.Id).ToArray(),
            "自定义模式硬分区与未列入兜底");
        Equal(true, records.SequenceEqual(snapshotBefore), "自定义排序仍不改变基础数组存储顺序");
    }

    private static void VerifyCountdownRelativeRulesRoundTrip()
    {
        const string json =
            """
            {
              "schemaVersion": 10,
              "timeZoneId": "China Standard Time",
              "displayPrecision": "Second",
              "monthlySalary": 0,
              "workStart": "09:00",
              "workEnd": "18:00",
              "themePreference": "Auto",
              "tags": [],
              "countdowns": [
                {
                  "id": "countdown-relative",
                  "name": "相对提醒边界",
                  "targetUtc": "2040-01-01T00:00:00.0000000+00:00",
                  "tagIds": [],
                  "reminderRules": [
                    {
                      "id": "relative-at-target",
                      "type": "countdownRelative",
                      "offsetMinutesBefore": 0
                    },
                    {
                      "id": "relative-at-maximum",
                      "type": "countdownRelative",
                      "offsetMinutesBefore": 5256000
                    }
                  ]
                }
              ],
              "notes": [],
              "reminderStates": {}
            }
            """;

        var loaded = SettingsContract.Deserialize(json).Settings;
        var rules = loaded.Countdowns.Single().ReminderRules;
        Equal(0, ((CountdownRelativeReminderRule)rules[0]).OffsetMinutesBefore, "相对规则到点边界");
        Equal(5_256_000, ((CountdownRelativeReminderRule)rules[1]).OffsetMinutesBefore, "相对规则最大提前边界");

        var first = SettingsContract.SerializeCanonical(loaded);
        var second = SettingsContract.SerializeCanonical(SettingsContract.Deserialize(first).Settings);
        Equal(first, second, "倒计时相对规则规范往返");
        using var canonical = JsonDocument.Parse(first);
        var firstRule = canonical.RootElement.GetProperty("countdowns")[0].GetProperty("reminderRules")[0];
        Equal("countdownRelative", firstRule.GetProperty("type").GetString(), "相对规则规范类型");
        Equal(false, firstRule.TryGetProperty("scheduledUtc", out _), "相对规则不缓存派生 UTC");
    }

    private static void VerifyCalendarRulesRoundTrip()
    {
        const string json =
            """
            {
              "schemaVersion": 10,
              "timeZoneId": "China Standard Time",
              "displayPrecision": "Second",
              "monthlySalary": 0,
              "workStart": "09:00",
              "workEnd": "18:00",
              "themePreference": "Auto",
              "tags": [],
              "countdowns": [],
              "notes": [
                {
                  "id": "calendar-note",
                  "text": "日历规则",
                  "date": "2032-01-01",
                  "isCompleted": false,
                  "tagIds": [],
                  "reminderRules": [
                    {
                      "id": "calendar-daily",
                      "type": "calendar",
                      "frequency": "daily",
                      "interval": 999,
                      "startDate": "2032-01-01",
                      "localTime": "09:05"
                    },
                    {
                      "id": "calendar-weekly",
                      "type": "calendar",
                      "frequency": "weekly",
                      "interval": 2,
                      "startDate": "2032-01-01",
                      "localTime": "10:10",
                      "weekdays": ["monday", "friday"]
                    },
                    {
                      "id": "calendar-monthly-last",
                      "type": "calendar",
                      "frequency": "monthly",
                      "interval": 1,
                      "startDate": "2032-01-01",
                      "localTime": "11:15",
                      "lastDay": true
                    },
                    {
                      "id": "calendar-yearly-leap",
                      "type": "calendar",
                      "frequency": "yearly",
                      "interval": 4,
                      "startDate": "2032-01-01",
                      "localTime": "12:20",
                      "month": 2,
                      "day": 29
                    }
                  ]
                }
              ],
              "reminderStates": {}
            }
            """;

        var loaded = SettingsContract.Deserialize(json).Settings;
        var rules = loaded.Notes.Single().ReminderRules.Cast<CalendarReminderRule>().ToArray();
        Equal(CalendarFrequency.Daily, rules[0].Frequency, "日规则频率");
        Equal(999, rules[0].Interval, "日规则最大间隔");
        Equal(new DateOnly(2032, 1, 1), rules[0].StartDate, "日规则北京时间起始日期");
        Equal(new TimeOnly(9, 5), rules[0].LocalTime, "日规则本地时间");
        SequenceEqual(
            new[] { DayOfWeek.Monday, DayOfWeek.Friday },
            ((WeeklyCalendarSelector)rules[1].Selector).Weekdays,
            "周规则星期选择器");
        Equal(true, ((MonthlyCalendarSelector)rules[2].Selector).LastDay, "月规则显式最后一天");
        Equal(2, ((YearlyCalendarSelector)rules[3].Selector).Month, "年规则月份选择器");
        Equal(29, ((YearlyCalendarSelector)rules[3].Selector).Day, "年规则日期选择器");

        var canonical = SettingsContract.SerializeCanonical(loaded);
        Equal(canonical, SettingsContract.SerializeCanonical(SettingsContract.Deserialize(canonical).Settings),
            "日历规则规范往返");
        using var document = JsonDocument.Parse(canonical);
        var serialized = document.RootElement.GetProperty("notes")[0].GetProperty("reminderRules");
        Equal("daily", serialized[0].GetProperty("frequency").GetString(), "规范日频率");
        Equal(false, serialized[0].TryGetProperty("weekdays", out _), "日规则不写其他选择器");
        Equal(true, serialized[2].GetProperty("lastDay").GetBoolean(), "规范显式最后一天");
        Equal(false, serialized[2].TryGetProperty("day", out _), "月末规则不写日期");
    }

    private static void VerifyCalendarOccurrences()
    {
        var daily = new CalendarReminderRule(
            "daily",
            CalendarFrequency.Daily,
            2,
            new DateOnly(2032, 1, 1),
            new TimeOnly(9, 5),
            new DailyCalendarSelector());
        Equal(
            new DateTimeOffset(2032, 1, 7, 1, 5, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                daily,
                afterExclusiveUtc: null,
                new DateTimeOffset(2032, 1, 8, 2, 0, 0, TimeSpan.Zero)),
            "两天间隔按北京时间计算并合并历史 occurrence");
        Equal(
            new DateTimeOffset(2032, 1, 7, 1, 5, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                daily,
                new DateTimeOffset(2032, 1, 5, 1, 5, 0, TimeSpan.Zero),
                new DateTimeOffset(2032, 1, 8, 2, 0, 0, TimeSpan.Zero)),
            "游标之后只返回最新 occurrence");

        var weekly = new CalendarReminderRule(
            "weekly",
            CalendarFrequency.Weekly,
            2,
            new DateOnly(2032, 1, 5),
            new TimeOnly(10, 10),
            new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Friday]));
        Equal(
            new DateTimeOffset(2032, 1, 23, 2, 10, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                weekly,
                afterExclusiveUtc: null,
                new DateTimeOffset(2032, 1, 31, 0, 0, 0, TimeSpan.Zero)),
            "双周多星期选择器");

        var monthlyThirtyFirst = new CalendarReminderRule(
            "monthly-31",
            CalendarFrequency.Monthly,
            1,
            new DateOnly(2031, 1, 1),
            new TimeOnly(8, 0),
            new MonthlyCalendarSelector(31, false));
        Equal(
            new DateTimeOffset(2031, 1, 31, 0, 0, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                monthlyThirtyFirst,
                afterExclusiveUtc: null,
                new DateTimeOffset(2031, 3, 15, 0, 0, 0, TimeSpan.Zero)),
            "不存在的二月三十一日被跳过而不夹取");

        var monthlyLastDay = monthlyThirtyFirst with
        {
            Id = "monthly-last",
            StartDate = new DateOnly(2032, 1, 1),
            Selector = new MonthlyCalendarSelector(null, true)
        };
        Equal(
            new DateTimeOffset(2032, 2, 29, 0, 0, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                monthlyLastDay,
                afterExclusiveUtc: null,
                new DateTimeOffset(2032, 3, 1, 0, 0, 0, TimeSpan.Zero)),
            "显式月末覆盖闰年二月");

        var yearlyLeapDay = new CalendarReminderRule(
            "yearly-leap",
            CalendarFrequency.Yearly,
            1,
            new DateOnly(2027, 1, 1),
            new TimeOnly(9, 30),
            new YearlyCalendarSelector(2, 29, false));
        Equal(
            new DateTimeOffset(2028, 2, 29, 1, 30, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                yearlyLeapDay,
                afterExclusiveUtc: null,
                new DateTimeOffset(2031, 3, 1, 0, 0, 0, TimeSpan.Zero)),
            "按年闰日跳过不存在年份");

        var yearlyLastDay = yearlyLeapDay with
        {
            Id = "yearly-last",
            Selector = new YearlyCalendarSelector(2, null, true)
        };
        Equal(
            new DateTimeOffset(2029, 2, 28, 1, 30, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                yearlyLastDay,
                afterExclusiveUtc: null,
                new DateTimeOffset(2029, 3, 1, 0, 0, 0, TimeSpan.Zero)),
            "按年显式月末覆盖平年二月");
        Equal(
            true,
            CalendarOccurrenceCalculator.IsOccurrence(
                yearlyLastDay,
                new DateTimeOffset(2028, 2, 29, 1, 30, 0, TimeSpan.Zero)),
            "规范 UTC occurrence 属于日历规则");
    }

    private static void VerifyCalendarRulesAreStrict()
    {
        var basis = SettingsContract.Deserialize(SettingsFixtures.VersionTen).Settings;
        var rule = new CalendarReminderRule(
            "calendar-cursor",
            CalendarFrequency.Monthly,
            1,
            new DateOnly(2031, 1, 1),
            new TimeOnly(8, 0),
            new MonthlyCalendarSelector(31, false));
        var note = basis.Notes.Single() with { ReminderRules = [rule] };
        var validCursor = new DateTimeOffset(2031, 3, 31, 0, 0, 0, TimeSpan.Zero);
        var valid = basis with
        {
            Countdowns = [],
            Notes = [note],
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [rule.Id] = new(rule.Id, validCursor, null)
            }
        };
        _ = SettingsContract.SerializeCanonical(valid);

        var clippedCursor = new DateTimeOffset(2031, 2, 28, 0, 0, 0, TimeSpan.Zero);
        var invalid = valid with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [rule.Id] = new(rule.Id, clippedCursor, null)
            }
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(invalid),
            "不存在日期不能夹取为月末 cursor");

        var canonical = SettingsContract.SerializeCanonical(valid);
        var invalidJsonCases = new[]
        {
            canonical.Replace("\"frequency\": \"monthly\"", "\"frequency\": \"hourly\"", StringComparison.Ordinal),
            canonical.Replace("\"interval\": 1", "\"interval\": 0", StringComparison.Ordinal),
            canonical.Replace("\"interval\": 1", "\"interval\": 1000", StringComparison.Ordinal),
            canonical.Replace("\"localTime\": \"08:00\"", "\"localTime\": \"08:00\",\n          \"count\": 2", StringComparison.Ordinal),
            canonical.Replace("\"day\": 31", "\"day\": 31,\n          \"lastDay\": true", StringComparison.Ordinal)
        };
        foreach (var invalidJson in invalidJsonCases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(invalidJson),
                "日历规则严格类型化子集");
        }

        var weeklyEmpty = valid with
        {
            Notes =
            [
                note with
                {
                    ReminderRules =
                    [
                        rule with
                        {
                            Frequency = CalendarFrequency.Weekly,
                            Selector = new WeeklyCalendarSelector([])
                        }
                    ]
                }
            ],
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(weeklyEmpty),
            "按周规则至少选择一个星期");
    }

    private static void VerifyOccurrenceKeyRoundTrip()
    {
        var rule = new FixedIntervalReminderRule(
            "rule-round-trip",
            new DateTimeOffset(2033, 1, 2, 3, 0, 0, TimeSpan.Zero),
            new ReminderInterval(15));
        var key = ReminderOccurrenceKey.Create(
            rule,
            new DateTimeOffset(2033, 1, 2, 4, 15, 0, TimeSpan.Zero));
        Equal(
            "rule-round-trip|2033-01-02T04:15:00.0000000+00:00",
            key.ToString(),
            "occurrence key 规范文本");
        Equal(true, ReminderOccurrenceKey.TryParse(key.ToString(), out var parsed), "occurrence key 可解析");
        Equal(key, parsed, "occurrence key 往返");
        Equal(false, ReminderOccurrenceKey.TryParse("rule-round-trip|2033-01-02T12:15:00.0000000+08:00", out _), "occurrence key 拒绝非 UTC 文本");
    }

    private static void VerifyAbsoluteOnceCursorBeforeScheduleIsRejected()
    {
        const string invalid =
            """
            {
              "schemaVersion": 10,
              "timeZoneId": "China Standard Time",
              "displayPrecision": "Second",
              "monthlySalary": 0,
              "workStart": "09:00",
              "workEnd": "18:00",
              "themePreference": "Auto",
              "tags": [],
              "countdowns": [],
              "notes": [
                {
                  "id": "note-cursor",
                  "text": "游标不能早于一次性计划",
                  "date": "2031-09-10",
                  "isCompleted": false,
                  "tagIds": [],
                  "reminderRules": [
                    {
                      "id": "rule-cursor",
                      "type": "absoluteOnce",
                      "scheduledUtc": "2031-09-10T02:30:00.0000000+00:00"
                    }
                  ]
                }
              ],
              "reminderStates": {
                "rule-cursor": {
                  "handledThroughUtc": "2031-09-10T02:29:00.0000000+00:00",
                  "lastDeliveredOccurrenceKey": null,
                  "lastDispositionOccurrenceKey": null,
                  "activeSnooze": null
                }
              }
            }
            """;

        Throws<SettingsValidationException>(
            () => SettingsContract.Deserialize(invalid),
            "absoluteOnce 规则游标早于计划时刻");
    }

    private static void VerifyVisibleFullDates()
    {
        Equal("2032 年 1 月 2 日", DateDisplay.FullDate(new DateOnly(2032, 1, 2)), "个位月日无前导零");
        var beforeMidnight = new DateTimeOffset(2031, 12, 31, 15, 59, 59, TimeSpan.Zero);
        Equal("2031 年 12 月 31 日 23:59:59", DateDisplay.FullMoment(beforeMidnight, includeSeconds: true), "北京时间跨年前一秒");
        Equal("2032 年 1 月 1 日 00:00:00", DateDisplay.FullMoment(beforeMidnight.AddSeconds(1), includeSeconds: true), "北京时间跨年午夜");
        Equal("2032 年 1 月 1 日 00:00", DateDisplay.FullMoment(beforeMidnight.AddSeconds(1)), "完整时刻分钟精度");
        Equal("2032 年 1 月 1 日 00:00", DateDisplay.FullMoment(beforeMidnight.AddSeconds(1).ToOffset(TimeSpan.FromHours(-5))), "输入偏移不改变北京时间");
        Equal("12 月 31 日 23:59", DateDisplay.Deadline(beforeMidnight), "截止跨年前一分钟");
        Equal("1 月 1 日 00:00", DateDisplay.Deadline(beforeMidnight.AddSeconds(1)), "截止跨年午夜");
        Equal("12 月 31 日", DateDisplay.MonthDay(beforeMidnight), "月日短日期跨年前一秒");
        Equal("1 月 1 日", DateDisplay.MonthDay(beforeMidnight.AddSeconds(1)), "月日短日期跨年午夜");
    }

    private static void VerifyVisibleNoteGroups()
    {
        var now = new DateTimeOffset(2031, 12, 31, 16, 0, 0, TimeSpan.Zero);
        Equal("今天 · 1 月 1 日", DateDisplay.NoteGroup(new DateOnly(2032, 1, 1), now), "午夜今天使用北京时间");
        Equal("昨天 · 2031 年 12 月 31 日", DateDisplay.NoteGroup(new DateOnly(2031, 12, 31), now), "跨年昨天保留年份");
        Equal("2031 年 12 月 30 日 · 周二", DateDisplay.NoteGroup(new DateOnly(2031, 12, 30), now), "跨年组头保留年份和周名");
        Equal("1 月 2 日 · 周五", DateDisplay.NoteGroup(new DateOnly(2032, 1, 2), now), "同年组头省略年份");
        Equal("今天 · 12 月 31 日", DateDisplay.NoteGroup(new DateOnly(2031, 12, 31), now.AddSeconds(-1)), "午夜前组头仍是今天");
        Equal("未设置日期", DateDisplay.NoteGroup(null, now), "历史未设日期不伪造日期");
    }

    private static void VerifyReminderTieBreakInvarianceAcrossCustomOrdering()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var baseUtc = new DateTimeOffset(2035, 8, 1, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(baseUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            // 同一计划触发时刻 t+1h，三条倒计时基础存储顺序为 [C1(远), C2(中), C3(近)]，混合绝对一次与相对规则。
            var triggerUtc = baseUtc.AddHours(1);
            var rule1 = new AbsoluteOnceReminderRule("tie-rule-1", triggerUtc);
            var rule2 = new CountdownRelativeReminderRule("tie-rule-2", 240); // target = t+5h -> t+1h
            var rule3 = new CountdownRelativeReminderRule("tie-rule-3", 60);  // target = t+2h -> t+1h
            Applied(workspace, new SaveCountdownChange(null, "倒计时一", baseUtc.AddHours(10), [], [rule1]), "保存倒计时一");
            Applied(workspace, new SaveCountdownChange(null, "倒计时二", baseUtc.AddHours(5), [], [rule2]), "保存倒计时二");
            Applied(workspace, new SaveCountdownChange(null, "倒计时三", baseUtc.AddHours(2), [], [rule3]), "保存倒计时三");

            string IdOf(string name) => workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;
            var id1 = IdOf("倒计时一");
            var id2 = IdOf("倒计时二");
            var id3 = IdOf("倒计时三");
            string[] expectedBaseOrder = [id1, id2, id3];
            string[] expectedDueSignature =
            [
                $"{id1}|{rule1.Id}|{triggerUtc:O}",
                $"{id2}|{rule2.Id}|{triggerUtc:O}",
                $"{id3}|{rule3.Id}|{triggerUtc:O}"
            ];

            void AssertReminderOrderUnchanged(string phase)
            {
                SequenceEqual(
                    expectedBaseOrder,
                    workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                    $"{phase} - 基础倒计时存储顺序不变");
                var due = workspace.GetDueReminderOccurrences(triggerUtc);
                SequenceEqual(
                    expectedDueSignature,
                    due.Select(d => $"{d.SourceId}|{d.Rule.Id}|{d.ScheduledUtc:O}").ToArray(),
                    $"{phase} - 同计划时刻提醒触发集合与平局顺序不变");
            }

            AssertReminderOrderUnchanged("默认按截止时间");

            Applied(workspace, new ReorderCountdownsChange([id3, id2, id1]), "自定义倒序 [3, 2, 1]");
            AssertReminderOrderUnchanged("自定义倒序后");

            Applied(workspace, new ReorderCountdownsChange([id2, id3, id1]), "自定义排列 [2, 3, 1]");
            AssertReminderOrderUnchanged("自定义排列后");

            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "恢复时间排序");
            AssertReminderOrderUnchanged("恢复时间排序后");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销恢复时间排序");
            AssertReminderOrderUnchanged("撤销恢复时间排序后");

            Equal(true, workspace.ApplyWithUndo(new DeleteCountdownChange(id2), WorkspaceUndoSurface.Main).Succeeded, "删除中间倒计时");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销删除中间倒计时");
            AssertReminderOrderUnchanged("删除并撤销恢复后");
        });
    }

    private static void VerifyFloatingCountdownProjectionCustomOrdering()
    {
        WithTemporaryDirectory(directory =>
        {
            var savedUtc = new DateTimeOffset(2034, 5, 6, 1, 30, 0, TimeSpan.Zero);
            var clock = new SettableClock(savedUtc);
            var workspace = DesktopWorkspace.Load(
                Path.Combine(directory, "settings.json"),
                new SettingsStore(clock: clock));
            var tagFocus = Applied(workspace, new CreateTagChange("重点", "#FF8A70"), "创建重点标签").CreatedTag!;
            Applied(workspace, new SaveCountdownChange(null, "一小时后", savedUtc.AddHours(1), []), "保存一小时后");
            Applied(workspace, new SaveCountdownChange(null, "五天后", savedUtc.AddDays(5), [tagFocus.Id]), "保存五天后");
            Applied(workspace, new SaveCountdownChange(null, "一天后", savedUtc.AddDays(1), [tagFocus.Id]), "保存一天后");

            string IdOf(string name) => workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;
            var id1h = IdOf("一小时后");
            var id5d = IdOf("五天后");
            var id1d = IdOf("一天后");

            var nowUtc = savedUtc.AddHours(2); // 一小时后已到期
            clock.UtcNow = nowUtc;
            var workdayEndUtc = new DateTimeOffset(2034, 5, 6, 10, 0, 0, TimeSpan.Zero);

            var deadlineView = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, false);
            SequenceEqual(["countdown:" + id1d, "countdown:" + id5d], deadlineView.Rows.Select(r => r.Key).ToArray(), "默认悬浮顺序");

            // 切入自定义顺序：五天后排在一天后前面。
            Applied(workspace, new ReorderCountdownsChange([id5d, id1d]), "悬浮窗自定义顺序把五天后放首位");
            var customSnapshot = workspace.Snapshot;

            // 1. 无筛选有效工作日（下班前）：距离下班固定首位为主项，自定义倒计时紧跟其后。
            var workdayView = FloatingCountdownProjection.Project(customSnapshot, nowUtc, workdayEndUtc, false);
            Equal(
                "WorkdayEnd/距离下班/主/0 天 06 小时 30 分钟 00 秒 | " +
                "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(workdayView),
                "工作日下班前距离下班置顶且个人倒计时按自定义序紧跟");

            // 2. 无筛选有效工作日下班收尾：收尾卡占主位，自定义倒计时作为次项按自定义序跟随。
            var completionView = FloatingCountdownProjection.Project(customSnapshot, nowUtc, null, true);
            Equal(true, completionView.ShowsWorkdayCompletion, "工作日收尾卡显示");
            Equal(
                "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(completionView),
                "工作日收尾卡后个人倒计时按自定义序作为次项");

            // 3. 非工作日或节假日日历未就绪：自定义顺序首位自动成为唯一大主项。
            var nonWorkdayView = FloatingCountdownProjection.Project(customSnapshot, nowUtc, null, false);
            Equal(
                "Countdown/五天后/主/4 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(nonWorkdayView),
                "非工作日或日历未就绪时自定义首位升为大主项");

            // 4. 筛选激活：系统卡退出，自定义顺序首位可见未到期倒计时成为大主项。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = [tagFocus.Id] });
            var filteredView = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, workdayEndUtc, false);
            Equal(
                "Countdown/五天后/主/4 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(filteredView),
                "筛选激活时自定义首位可见倒计时成为大主项");
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);

            // 5. 渲染签名：排序变化刷新签名，常规逐秒刷新签名不变。
            Equal(
                false,
                deadlineView.SignatureEntries.SequenceEqual(nonWorkdayView.SignatureEntries),
                "切入自定义排序改变悬浮窗渲染签名");
            var nextSecondView = FloatingCountdownProjection.Project(customSnapshot, nowUtc.AddSeconds(1), null, false);
            SequenceEqual(
                nonWorkdayView.SignatureEntries,
                nextSecondView.SignatureEntries,
                "自定义顺序下常规逐秒刷新保持渲染签名不变");

            // 6. 恢复按截止时间排序立即改变签名并还原顺序。
            Applied(workspace, new ResetCountdownOrderChange(), "恢复按截止时间排序");
            var resetView = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, false);
            Equal(
                false,
                nonWorkdayView.SignatureEntries.SequenceEqual(resetView.SignatureEntries),
                "恢复时间排序改变悬浮窗渲染签名");
            SequenceEqual(
                deadlineView.SignatureEntries,
                resetView.SignatureEntries,
                "恢复时间排序后签名与原按截止时间一致");
        });
    }

    private static void VerifyReminderSchedulerNextDueGating()
    {
        var baseUtc = new DateTimeOffset(2032, 3, 1, 0, 58, 0, TimeSpan.Zero); // 北京时间 2032-03-01 08:58:00
        var onceRule = new AbsoluteOnceReminderRule("gate-once", baseUtc.AddMinutes(1)); // 08:59:00
        var repeatRule = new FixedIntervalReminderRule("gate-repeat", baseUtc.AddMinutes(2), new ReminderInterval(5)); // 09:00:00, 09:05:00...
        var relativeRule = new CountdownRelativeReminderRule("gate-relative", 30); // target 09:33 -> 09:03:00
        var dailyCalendar = new CalendarReminderRule(
            "gate-cal-daily",
            CalendarFrequency.Daily,
            2,
            new DateOnly(2032, 3, 1),
            new TimeOnly(9, 4), // 01:04:00Z
            new DailyCalendarSelector());
        var monthlyLastDayCalendar = new CalendarReminderRule(
            "gate-cal-month-last",
            CalendarFrequency.Monthly,
            1,
            new DateOnly(2032, 3, 1),
            new TimeOnly(9, 10),
            new MonthlyCalendarSelector(null, true)); // 2032-03-31 09:10

        var countdown = new CountdownRecord(
            "gate-countdown",
            "门控倒计时",
            baseUtc.AddMinutes(35), // 09:33:00
            Array.Empty<string>(),
            [relativeRule, monthlyLastDayCalendar]);
        var note = new NoteRecord(
            "gate-note",
            "门控便签",
            "2032-03-01",
            false,
            Array.Empty<string>(),
            [onceRule, repeatRule, dailyCalendar]);
        var settings = new CountdownSettings(
            [countdown],
            [note],
            Array.Empty<TagRecord>(),
            CountdownSettings.Empty.Preferences,
            new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase));

        var latestCalls = 0;
        var nextCalls = 0;
        var scheduler = new ReminderScheduler(
            (rule, afterExclusiveUtc, atOrBeforeUtc) =>
            {
                latestCalls++;
                return CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(rule, afterExclusiveUtc, atOrBeforeUtc);
            },
            (rule, afterExclusiveUtc) =>
            {
                nextCalls++;
                return CalendarOccurrenceCalculator.GetNextOccurrenceUtc(rule, afterExclusiveUtc);
            });
        scheduler.Initialize(settings, baseUtc);

        // 首次扫描执行一次日历查询，并建立下一次到期门控（08:59:00）。
        var initialDue = scheduler.GetDueOccurrences(settings, baseUtc);
        AssertDueOccurrencesEqual(EvaluateUncachedDueOccurrences(settings, baseUtc), initialDue, "初始空闲扫描");
        Equal(2, latestCalls, "初始扫描两条日历规则各查一次最新 occurrence");
        Equal(2, nextCalls, "初始扫描两条日历规则各计算一次下一 occurrence");
        RejectsWrite(
            () => ((IList<DueReminderOccurrence>)initialDue).Clear(),
            "门控返回空结果只读");

        // 在 08:58:00 到 08:58:59.9999999 之间按 250ms 推进，日历查询次数必须完全为 0。
        var latestAfterInit = latestCalls;
        var nextAfterInit = nextCalls;
        for (var ms = 250; ms < 60_000; ms += 250)
        {
            var tickUtc = baseUtc.AddMilliseconds(ms);
            var idleDue = scheduler.GetDueOccurrences(settings, tickUtc);
            Equal(0, idleDue.Count, $"空闲拍 +{ms}ms 无到期");
        }

        var oneTickBeforeOnce = onceRule.ScheduledUtc.AddTicks(-1);
        Equal(0, scheduler.GetDueOccurrences(settings, oneTickBeforeOnce).Count, "首个到期前 1 tick 仍无到期");
        Equal(latestAfterInit, latestCalls, "空闲门控期间不调用 GetLatestOccurrenceUtc");
        Equal(nextAfterInit, nextCalls, "空闲门控期间不调用 GetNextOccurrenceUtc");

        // 到达首个到期时刻 +20ms（模拟 InteractiveClockCadence 同秒落地）：门控立即打开并精确命中。
        var onceSameSecondUtc = onceRule.ScheduledUtc.AddMilliseconds(20);
        var atOnce = scheduler.GetDueOccurrences(settings, onceSameSecondUtc);
        AssertDueOccurrencesEqual(EvaluateUncachedDueOccurrences(settings, onceSameSecondUtc), atOnce, "一次性规则同秒到期");
        Equal(1, atOnce.Count, "一次性规则到点条目数");
        Equal(onceRule.Id, atOnce[0].Rule.Id, "一次性规则到点 ID");
        RejectsWrite(
            () => ((IList<DueReminderOccurrence>)atOnce).Clear(),
            "门控返回非空结果只读");

        // 未确认前继续在 [08:59:00.020, 09:00:00) 推进，门控稳定复用结果，不再重复枚举日历。
        var latestAtOnce = latestCalls;
        var nextAtOnce = nextCalls;
        var duringOnceUtc = onceRule.ScheduledUtc.AddSeconds(30);
        var repeatedOnce = scheduler.GetDueOccurrences(settings, duringOnceUtc);
        AssertDueOccurrencesEqual(EvaluateUncachedDueOccurrences(settings, duringOnceUtc), repeatedOnce, "待处理窗口内复用");
        Equal(latestAtOnce, latestCalls, "待处理窗口内不重复调用 GetLatestOccurrenceUtc");
        Equal(nextAtOnce, nextCalls, "待处理窗口内不重复调用 GetNextOccurrenceUtc");

        // 确认送达并处置 once 后更换 settings：门控立即失效，09:00:00 之前不重扫，09:00:00 同秒触发 repeat。
        var onceKey = ReminderOccurrenceKey.Create(onceRule, onceRule.ScheduledUtc).ToString();
        var afterOnceDisposed = settings with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [onceRule.Id] = new(onceRule.Id, onceRule.ScheduledUtc, onceKey, onceKey)
            }
        };
        scheduler.Synchronize(settings, afterOnceDisposed, duringOnceUtc);
        Equal(0, scheduler.GetDueOccurrences(afterOnceDisposed, duringOnceUtc).Count, "处置后 08:59:30 无到期");
        var latestBeforeRepeat = latestCalls;
        Equal(0, scheduler.GetDueOccurrences(afterOnceDisposed, repeatRule.FirstDueUtc.AddTicks(-1)).Count, "重复规则到期前 1 tick");
        Equal(latestBeforeRepeat, latestCalls, "重复规则到期前门控命中");

        var atRepeat = scheduler.GetDueOccurrences(afterOnceDisposed, repeatRule.FirstDueUtc.AddMilliseconds(20));
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(afterOnceDisposed, repeatRule.FirstDueUtc.AddMilliseconds(20)),
            atRepeat,
            "固定间隔规则同秒到期");
        Equal(repeatRule.Id, atRepeat.Single().Rule.Id, "固定间隔规则到点 ID");

        // ConfirmDisplayed 使门控立即失效，下一周期（09:05）之前不会重扫。
        var repeatKey = ReminderOccurrenceKey.Create(repeatRule, repeatRule.FirstDueUtc).ToString();
        var afterRepeatDisposed = afterOnceDisposed with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(afterOnceDisposed.ReminderStates, StringComparer.OrdinalIgnoreCase)
            {
                [repeatRule.Id] = new(repeatRule.Id, repeatRule.FirstDueUtc, repeatKey, repeatKey)
            }
        };
        scheduler.ConfirmDisplayed(new NoteReminderSource(note), repeatRule.Id, repeatRule.FirstDueUtc);
        scheduler.Synchronize(afterOnceDisposed, afterRepeatDisposed, repeatRule.FirstDueUtc.AddSeconds(1));
        Equal(0, scheduler.GetDueOccurrences(afterRepeatDisposed, repeatRule.FirstDueUtc.AddSeconds(2)).Count, "确认固定间隔后空闲");

        // 09:03:00 触发倒计时相对规则。
        var relativeDueUtc = countdown.TargetUtc.AddMinutes(-relativeRule.OffsetMinutesBefore);
        var latestBeforeRelative = latestCalls;
        Equal(0, scheduler.GetDueOccurrences(afterRepeatDisposed, relativeDueUtc.AddMilliseconds(-250)).Count, "相对规则到期前 250ms");
        Equal(latestBeforeRelative, latestCalls, "相对规则到期前不重扫日历");
        var atRelative = scheduler.GetDueOccurrences(afterRepeatDisposed, relativeDueUtc.AddMilliseconds(20));
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(afterRepeatDisposed, relativeDueUtc.AddMilliseconds(20)),
            atRelative,
            "倒计时相对规则同秒到期");
        Equal(relativeRule.Id, atRelative.Single().Rule.Id, "倒计时相对规则到点 ID");

        // 系统时钟回拨：回到 09:01:00（小于 ValidFromInclusiveUtc），门控必须立即重算，不再返回 09:03 的相对提醒。
        var jumpedBackUtc = baseUtc.AddMinutes(3); // 09:01:00
        var afterJumpBack = scheduler.GetDueOccurrences(afterRepeatDisposed, jumpedBackUtc);
        AssertDueOccurrencesEqual(EvaluateUncachedDueOccurrences(afterRepeatDisposed, jumpedBackUtc), afterJumpBack, "时钟回拨至相对规则之前");
        Equal(0, afterJumpBack.Count, "时钟回拨后不再误报未到达的相对提醒");

        // 回拨后继续正常推进，到达 09:04:00 时两条规则（相对 09:03 与日历 09:04）都准确命中。
        var dailyFirstUtc = new DateTimeOffset(2032, 3, 1, 1, 4, 0, TimeSpan.Zero);
        var atDaily = scheduler.GetDueOccurrences(afterRepeatDisposed, dailyFirstUtc.AddMilliseconds(20));
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(afterRepeatDisposed, dailyFirstUtc.AddMilliseconds(20)),
            atDaily,
            "回拨后推进至日历规则到期");
        SequenceEqual(
            new[] { relativeRule.Id, dailyCalendar.Id },
            atDaily.Select(static item => item.Rule.Id).ToArray(),
            "回拨后再推进命中相对与日历规则");

        // 长时间停顿 / 睡眠恢复（跳过 10 天至 2032-03-11 09:05）：每条规则只合并返回最新错过 occurrence。
        var afterLongSleepUtc = new DateTimeOffset(2032, 3, 11, 1, 5, 0, TimeSpan.Zero);
        var afterSleepDue = scheduler.GetDueOccurrences(afterRepeatDisposed, afterLongSleepUtc);
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(afterRepeatDisposed, afterLongSleepUtc),
            afterSleepDue,
            "睡眠恢复十天后合并补发");
        Equal(
            new DateTimeOffset(2032, 3, 11, 1, 4, 0, TimeSpan.Zero),
            afterSleepDue.Single(item => item.Rule.Id == dailyCalendar.Id).ScheduledUtc,
            "日历规则只返回最新错过 occurrence");
        Equal(
            new DateTimeOffset(2032, 3, 11, 1, 5, 0, TimeSpan.Zero),
            afterSleepDue.Single(item => item.Rule.Id == repeatRule.Id).ScheduledUtc,
            "固定间隔规则只返回最新错过 occurrence");

        // 未处置已送达 occurrence 在时钟回拨到其计划时刻之前时隐藏，时间重新到达时必须立即重现。
        var deliveredCalendarUtc = new DateTimeOffset(2032, 3, 11, 1, 4, 0, TimeSpan.Zero);
        var deliveredCalendarKey = ReminderOccurrenceKey.Create(dailyCalendar, deliveredCalendarUtc).ToString();
        var unresolvedCalendarOnly = CountdownSettings.Empty with
        {
            Notes = [note with { ReminderRules = [dailyCalendar] }],
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [dailyCalendar.Id] = new(dailyCalendar.Id, deliveredCalendarUtc, deliveredCalendarKey, null)
            }
        };
        var beforeDeliveredUtc = deliveredCalendarUtc.AddMinutes(-10);
        Equal(0, scheduler.GetDueOccurrences(unresolvedCalendarOnly, beforeDeliveredUtc).Count, "回拨至已送达未处置时刻之前暂不出现");
        var latestBeforeUnresolved = latestCalls;
        Equal(0, scheduler.GetDueOccurrences(unresolvedCalendarOnly, deliveredCalendarUtc.AddTicks(-1)).Count, "已送达未处置时刻前 1 tick 门控命中");
        Equal(latestBeforeUnresolved, latestCalls, "回拨后等待已送达未处置时刻不重扫日历");
        var reappeared = scheduler.GetDueOccurrences(unresolvedCalendarOnly, deliveredCalendarUtc);
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(unresolvedCalendarOnly, deliveredCalendarUtc),
            reappeared,
            "重新到达已送达未处置时刻立即出现");
        Equal(deliveredCalendarUtc, reappeared.Single().ScheduledUtc, "重新出现的未处置 occurrence 时刻");

        // 空规则集合稳定命中空门控（NextCheckAtUtc == null），修改设置后立即重算。
        var emptySettings = CountdownSettings.Empty;
        Equal(0, scheduler.GetDueOccurrences(emptySettings, baseUtc).Count, "空规则初次扫描");
        Equal(0, scheduler.GetDueOccurrences(emptySettings, baseUtc.AddYears(5)).Count, "空规则推进五年仍为空");
        var addedFuture = emptySettings with
        {
            Notes = [note with { ReminderRules = [onceRule] }]
        };
        Equal(1, scheduler.GetDueOccurrences(addedFuture, onceRule.ScheduledUtc).Count, "更换设置实例后立即重算");

        // 单参自定义日历委托构造保留失败闭锁与每次调用语义，不静默绕过自定义委托。
        var customCalls = 0;
        var customScheduler = new ReminderScheduler((rule, afterUtc, atOrBeforeUtc) =>
        {
            customCalls++;
            return CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(rule, afterUtc, atOrBeforeUtc);
        });
        var singleCalSettings = CountdownSettings.Empty with
        {
            Notes = [note with { ReminderRules = [dailyCalendar] }]
        };
        _ = customScheduler.GetDueOccurrences(singleCalSettings, baseUtc);
        _ = customScheduler.GetDueOccurrences(singleCalSettings, baseUtc.AddSeconds(1));
        Equal(2, customCalls, "单参自定义日历委托构造不绕过调用方委托");
    }

    private static void VerifyReminderDueScanMatchesUncachedOracle()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var baseUtc = new DateTimeOffset(2032, 1, 30, 0, 58, 0, TimeSpan.Zero); // 北京时间 2032-01-30 08:58:00（闰年）
            var clock = new SettableClock(baseUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            IReadOnlyList<DueReminderOccurrence> AssertDueMatchesOracle(DateTimeOffset atUtc, string step)
            {
                var actual = workspace.GetDueReminderOccurrences(atUtc);
                var diskSettings = new SettingsStore(clock: new FixedClock(atUtc)).Load(settingsPath).Settings;
                var expected = EvaluateUncachedDueOccurrences(diskSettings, atUtc);
                AssertDueOccurrencesEqual(expected, actual, step);

                var expectedNotes = expected
                    .Where(static item => item.Source is NoteReminderSource)
                    .Select(static item => ((NoteReminderSource)item.Source).Note.Id)
                    .ToArray();
                var actualNotes = workspace.GetDueReminders(atUtc)
                    .Select(static item => item.Id)
                    .ToArray();
                SequenceEqual(expectedNotes, actualNotes, $"{step} - GetDueReminders 便签 ID 顺序");
                return actual;
            }

            // 构造覆盖四类规则（一次性、固定间隔、倒计时相对、四频率日历）与两类来源的组合。
            var noteOnce = new AbsoluteOnceReminderRule("eq-once", baseUtc.AddMinutes(1)); // 01-30 08:59:00
            var noteRepeat = new FixedIntervalReminderRule("eq-repeat", baseUtc.AddMinutes(2), new ReminderInterval(10)); // 09:00, 09:10...
            var noteWeekly = new CalendarReminderRule(
                "eq-cal-weekly",
                CalendarFrequency.Weekly,
                1,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 3), // 01-30 周五 09:03 -> 01:03Z
                new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Friday]));
            var noteMonthly31 = new CalendarReminderRule(
                "eq-cal-month31",
                CalendarFrequency.Monthly,
                1,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 4), // 01-31 09:04，跳过二月，03-31 09:04
                new MonthlyCalendarSelector(31, false));

            var countdownRelative = new CountdownRelativeReminderRule("eq-relative", 30); // target 09:32 -> 09:02:00
            var countdownDaily = new CalendarReminderRule(
                "eq-cal-daily",
                CalendarFrequency.Daily,
                2,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 5), // 01-30 09:05, 02-01 09:05...
                new DailyCalendarSelector());
            var countdownMonthLast = new CalendarReminderRule(
                "eq-cal-month-last",
                CalendarFrequency.Monthly,
                1,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 6), // 01-31, 02-29(闰), 03-31
                new MonthlyCalendarSelector(null, true));
            var countdownYearlyLeap = new CalendarReminderRule(
                "eq-cal-yearly-leap",
                CalendarFrequency.Yearly,
                1,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 7), // 2032-02-29 09:07, 2036-02-29 09:07
                new YearlyCalendarSelector(2, 29, false));

            Applied(
                workspace,
                new SaveNoteChange(
                    null,
                    "等价验证便签",
                    new DateTime(2032, 1, 30),
                    false,
                    [],
                    [noteOnce, noteRepeat, noteWeekly, noteMonthly31]),
                "保存四规则便签");
            Applied(
                workspace,
                new SaveCountdownChange(
                    null,
                    "等价验证倒计时",
                    baseUtc.AddMinutes(34), // 09:32:00
                    [],
                    [countdownRelative, countdownDaily, countdownMonthLast, countdownYearlyLeap]),
                "保存四规则倒计时");

            var noteId = workspace.Snapshot.Settings.Notes.Single().Id;
            var countdownId = workspace.Snapshot.Settings.Countdowns.Single().Id;

            // 空闲窗口内连续 250ms 推进：复用空集合且与无缓存基准逐项一致。
            var idleFirst = AssertDueMatchesOracle(baseUtc, "初始空闲");
            var idleNotesFirst = workspace.GetDueReminders(baseUtc);
            var idleSecond = AssertDueMatchesOracle(baseUtc.AddMilliseconds(250), "推进 250ms 空闲");
            var idleNotesSecond = workspace.GetDueReminders(baseUtc.AddMilliseconds(250));
            Equal(true, ReferenceEquals(idleFirst, idleSecond), "空闲门控复用空发生项集合");
            Equal(true, ReferenceEquals(idleNotesFirst, idleNotesSecond), "空闲门控复用空便签集合");
            RejectsWrite(() => ((IList<DueReminderOccurrence>)idleFirst).Clear(), "空闲空发生项集合只读");

            // 逐 250ms 推进穿过 08:59 (once)、09:00 (repeat)、09:02 (relative)、09:03 (weekly)、09:05 (daily)。
            AssertDueMatchesOracle(noteOnce.ScheduledUtc.AddTicks(-1), "once 到期前 1 tick");
            var atOnce = AssertDueMatchesOracle(noteOnce.ScheduledUtc.AddMilliseconds(20), "once 同秒到期");
            var atOnceRepeatRead = AssertDueMatchesOracle(noteOnce.ScheduledUtc.AddMilliseconds(270), "once 待确认窗口复用");
            Equal(true, ReferenceEquals(atOnce, atOnceRepeatRead), "待处理窗口命中门控复用冻结发生项");
            RejectsWrite(() => ((IList<DueReminderOccurrence>)atOnce).Clear(), "非空冻结发生项只读");

            // 确认送达 once，并做亚秒级稍后提醒（08:59:00.530 + 10 分钟 = 09:09:00.530）。
            clock.UtcNow = noteOnce.ScheduledUtc.AddMilliseconds(530);
            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, noteId, noteOnce.Id, noteOnce.ScheduledUtc).Succeeded, "确认 once 送达");
            AssertDueMatchesOracle(clock.UtcNow, "确认 once 送达后未处置仍保留");
            Equal(
                true,
                workspace.SnoozeReminder(ReminderSourceKind.Note, noteId, noteOnce.Id, noteOnce.ScheduledUtc, ReminderSnoozeOption.TenMinutes, null).Succeeded,
                "亚秒级稍后 once 十分钟");
            var snoozeUntilUtc = clock.UtcNow.AddMinutes(10);
            AssertDueMatchesOracle(clock.UtcNow, "稍后后立即抑制 once");
            AssertDueMatchesOracle(baseUtc.AddMinutes(-2), "稍后期间时钟回拨至原计划时刻之前");
            AssertDueMatchesOracle(snoozeUntilUtc.AddTicks(-1), "亚秒级稍后到期前 1 tick");
            var atSnoozeExpiry = AssertDueMatchesOracle(snoozeUntilUtc, "亚秒级稍后精确到点立即出现");
            Equal(true, atSnoozeExpiry.Any(item => item.Rule.Id == noteOnce.Id && item.ScheduledUtc == noteOnce.ScheduledUtc), "亚秒级稍后原 occurrence 恢复");
            Equal(true, workspace.AcknowledgeReminder(ReminderSourceKind.Note, noteId, noteOnce.Id, noteOnce.ScheduledUtc).Succeeded, "知道了 once");
            AssertDueMatchesOracle(snoozeUntilUtc, "知道了 once 后立即移除");

            // 确认并处置已到点的 repeat、relative、weekly、daily；同时验证倒计时目标前移/后移与已送达旧 occurrence 共存。
            var dueAtSnooze = AssertDueMatchesOracle(snoozeUntilUtc, "09:09 时的到期批次");
            var relativeDue = dueAtSnooze.Single(item => item.Rule.Id == countdownRelative.Id);
            var weeklyDue = dueAtSnooze.Single(item => item.Rule.Id == noteWeekly.Id);
            var dailyDue = dueAtSnooze.Single(item => item.Rule.Id == countdownDaily.Id);
            var repeatDue = dueAtSnooze.Single(item => item.Rule.Id == noteRepeat.Id);

            // 验证冻结的周日历规则内部 Weekdays 仍不可写污染缓存。
            RejectsWrite(
                () => ((IList<DayOfWeek>)((WeeklyCalendarSelector)((CalendarReminderRule)weeklyDue.Rule).Selector).Weekdays)[0] = DayOfWeek.Sunday,
                "冻结周日历发生项 Weekdays 只读");

            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, countdownId, countdownRelative.Id, relativeDue.ScheduledUtc).Succeeded, "送达倒计时相对提醒");
            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, noteId, noteWeekly.Id, weeklyDue.ScheduledUtc).Succeeded, "送达周日历提醒");
            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, countdownId, countdownDaily.Id, dailyDue.ScheduledUtc).Succeeded, "送达两日日历提醒");
            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, noteId, noteRepeat.Id, repeatDue.ScheduledUtc).Succeeded, "送达固定间隔提醒");

            // 已送达未处置的相对提醒在倒计时目标后移时仍保留，处置后重算新目标派生时刻。
            var currentCountdown = workspace.Snapshot.Settings.Countdowns.Single();
            var movedTargetUtc = baseUtc.AddMinutes(50); // 09:48 -> 新派生 09:18
            clock.UtcNow = snoozeUntilUtc;
            Applied(
                workspace,
                new SaveCountdownChange(currentCountdown.Id, currentCountdown.Name, movedTargetUtc, currentCountdown.TagIds, currentCountdown.ReminderRules),
                "目标后移保留已送达旧相对提醒");
            AssertDueMatchesOracle(snoozeUntilUtc, "目标后移后旧未处置相对提醒仍在");
            Equal(
                true,
                workspace.AcknowledgeReminders(
                    [
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Countdown, countdownId, countdownRelative.Id, relativeDue.ScheduledUtc),
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Note, noteId, noteWeekly.Id, weeklyDue.ScheduledUtc),
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Countdown, countdownId, countdownDaily.Id, dailyDue.ScheduledUtc),
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Note, noteId, noteRepeat.Id, repeatDue.ScheduledUtc)
                    ]).Succeeded,
                "批量知道了四条提醒");
            AssertDueMatchesOracle(snoozeUntilUtc, "批量知道了后全部清除");

            // 时钟回拨到 08:57（早于所有规则与 HandledThroughUtc），再正常推进回 09:18（新相对时刻）。
            AssertDueMatchesOracle(baseUtc.AddMinutes(-1), "时钟回拨至所有规则之前");
            AssertDueMatchesOracle(baseUtc.AddMinutes(12), "回拨后回到 09:10（repeat 新周期）");
            AssertDueMatchesOracle(movedTargetUtc.AddMinutes(-countdownRelative.OffsetMinutesBefore).AddTicks(-1), "新相对派生时刻前 1 tick");
            var atMovedRelative = AssertDueMatchesOracle(movedTargetUtc.AddMinutes(-countdownRelative.OffsetMinutesBefore), "新相对派生时刻精确到期");
            Equal(true, atMovedRelative.Any(item => item.Rule.Id == countdownRelative.Id), "目标后移后的新相对提醒到期");

            // 长时间停顿 / 睡眠恢复：跳过一个月到达 2032-02-29 09:10（闰年二月末 + 闰日年规则），再跳到 2036-03-01（4 年闰日）。
            var leapDayUtc = new DateTimeOffset(2032, 2, 29, 1, 10, 0, TimeSpan.Zero);
            var atLeapDay = AssertDueMatchesOracle(leapDayUtc, "长时间停顿至闰年 2 月 29 日");
            Equal(
                new DateTimeOffset(2032, 2, 29, 1, 6, 0, TimeSpan.Zero),
                atLeapDay.Single(item => item.Rule.Id == countdownMonthLast.Id).ScheduledUtc,
                "月末规则命中闰年 2 月 29 日");
            Equal(
                new DateTimeOffset(2032, 2, 29, 1, 7, 0, TimeSpan.Zero),
                atLeapDay.Single(item => item.Rule.Id == countdownYearlyLeap.Id).ScheduledUtc,
                "年闰日规则命中 2032-02-29");
            Equal(
                new DateTimeOffset(2032, 1, 31, 1, 4, 0, TimeSpan.Zero),
                atLeapDay.Single(item => item.Rule.Id == noteMonthly31.Id).ScheduledUtc,
                "月 31 日规则跳过 2 月并保留 1 月 31 日最新错过 occurrence");

            var fourYearsLaterUtc = new DateTimeOffset(2036, 3, 1, 2, 0, 0, TimeSpan.Zero);
            var atFourYears = AssertDueMatchesOracle(fourYearsLaterUtc, "四年长停顿合并至最新错过 occurrence");
            Equal(
                new DateTimeOffset(2036, 2, 29, 1, 7, 0, TimeSpan.Zero),
                atFourYears.Single(item => item.Rule.Id == countdownYearlyLeap.Id).ScheduledUtc,
                "四年长停顿后年闰日规则只补发 2036-02-29");

            // 完成便签与重新打开（通过撤销完成）：立即重算且与无缓存基准一致。
            clock.UtcNow = fourYearsLaterUtc;
            Equal(true, workspace.ApplyWithUndo(new SetNoteCompletionChange(noteId, true), WorkspaceUndoSurface.Main).Succeeded, "完成便签推进游标");
            var afterComplete = AssertDueMatchesOracle(fourYearsLaterUtc, "完成便签后立即移除便签全部提醒");
            Equal(false, afterComplete.Any(item => item.SourceKind == ReminderSourceKind.Note), "完成便签后无便签到期提醒");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销完成重新打开便签");
            AssertDueMatchesOracle(fourYearsLaterUtc, "重新打开便签后不补发历史周期");
            AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(10), "重新打开便签后未来周期照常到期");

            // 规则改期、删除便签与撤销删除：门控立即失效重算，与无缓存基准一致。
            var editedDaily = countdownDaily with { LocalTime = new TimeOnly(10, 5) }; // 02:05:00Z，较 fourYearsLaterUtc 晚 5 分钟
            var latestCountdown = workspace.Snapshot.Settings.Countdowns.Single();
            Applied(
                workspace,
                new SaveCountdownChange(
                    latestCountdown.Id,
                    latestCountdown.Name,
                    fourYearsLaterUtc.AddDays(10),
                    latestCountdown.TagIds,
                    [countdownRelative, editedDaily, countdownMonthLast, countdownYearlyLeap]),
                "修改日历规则本地时间");
            AssertDueMatchesOracle(fourYearsLaterUtc, "日历改期后立即重算");
            AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(5).AddTicks(-1), "日历改期新时刻前 1 tick");
            var atEditedDaily = AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(5), "日历改期新时刻精确到期");
            Equal(true, atEditedDaily.Any(item => item.Rule.Id == editedDaily.Id), "改期后的日历规则立即按新时刻到期");

            Equal(true, workspace.ApplyWithUndo(new DeleteNoteChange(noteId), WorkspaceUndoSurface.Floating).Succeeded, "带撤销删除便签");
            AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(10), "删除便签后立即移除其到期提醒");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销删除便签");
            AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(10), "撤销删除便签后立即恢复其到期提醒");

            // 冷启动：在已落盘、包含多条错过规则的设置文件上新加载 DesktopWorkspace，只补发每条规则最新错过项。
            var coldStartUtc = fourYearsLaterUtc.AddDays(5);
            var coldWorkspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new FixedClock(coldStartUtc)));
            var coldActual = coldWorkspace.GetDueReminderOccurrences(coldStartUtc);
            var coldExpected = EvaluateUncachedDueOccurrences(
                new SettingsStore(clock: new FixedClock(coldStartUtc)).Load(settingsPath).Settings,
                coldStartUtc);
            AssertDueOccurrencesEqual(coldExpected, coldActual, "冷启动仅补发每条规则最新错过发生项");
            Equal(
                coldActual.Count,
                coldActual.Select(static item => item.Rule.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                "冷启动每条规则最多一条 occurrence");
        });
    }

    private static IReadOnlyList<DueReminderOccurrence> EvaluateUncachedDueOccurrences(
        CountdownSettings settings,
        DateTimeOffset nowUtc)
    {
        var due = new List<DueReminderOccurrence>();
        var sources = settings.Countdowns
            .Select(static countdown => (ReminderSource)new CountdownReminderSource(countdown))
            .Concat(settings.Notes
                .Where(static note => !note.IsCompleted)
                .Select(static note => (ReminderSource)new NoteReminderSource(note)));
        foreach (var source in sources)
        {
            foreach (var rule in source.ReminderRules)
            {
                if (OracleTryGetUnresolved(settings, rule, nowUtc, out var unresolvedScheduledUtc))
                {
                    due.Add(new DueReminderOccurrence(source, rule, unresolvedScheduledUtc));
                    continue;
                }

                if (settings.ReminderStates.TryGetValue(rule.Id, out var snoozeState) &&
                    snoozeState.ActiveSnooze is { } snooze &&
                    nowUtc < snooze.SnoozeUntilUtc)
                {
                    continue;
                }

                switch (rule)
                {
                    case AbsoluteOnceReminderRule once:
                    {
                        var handled = settings.ReminderStates.TryGetValue(once.Id, out var onceState) &&
                                      onceState.HandledThroughUtc is { } handledThroughUtc &&
                                      handledThroughUtc >= once.ScheduledUtc;
                        if (nowUtc >= once.ScheduledUtc && !handled)
                        {
                            due.Add(new DueReminderOccurrence(source, once, once.ScheduledUtc));
                        }

                        break;
                    }
                    case CountdownRelativeReminderRule relative:
                    {
                        var scheduledUtc = ReminderSchedule.GetScheduledUtc(
                            relative,
                            nowUtc,
                            source.CountdownTargetUtc);
                        var handled = settings.ReminderStates.TryGetValue(relative.Id, out var relativeState) &&
                                      relativeState.HandledThroughUtc == scheduledUtc.ToUniversalTime();
                        if (nowUtc >= scheduledUtc && !handled)
                        {
                            due.Add(new DueReminderOccurrence(source, relative, scheduledUtc));
                        }

                        break;
                    }
                    case CalendarReminderRule calendar:
                    {
                        settings.ReminderStates.TryGetValue(calendar.Id, out var calendarState);
                        var scheduledUtc = CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                            calendar,
                            calendarState?.HandledThroughUtc,
                            nowUtc);
                        if (scheduledUtc is not null)
                        {
                            due.Add(new DueReminderOccurrence(source, calendar, scheduledUtc.Value));
                        }

                        break;
                    }
                    case FixedIntervalReminderRule repeating:
                    {
                        if (nowUtc < repeating.FirstDueUtc)
                        {
                            break;
                        }

                        var cycle = (long)Math.Floor((nowUtc - repeating.FirstDueUtc).TotalMinutes /
                            repeating.Interval.Minutes) + 1;
                        long lastCycle = 0;
                        if (settings.ReminderStates.TryGetValue(repeating.Id, out var repeatState) &&
                            repeatState.HandledThroughUtc is { } handledThroughUtc &&
                            handledThroughUtc >= repeating.FirstDueUtc)
                        {
                            lastCycle = (handledThroughUtc.Ticks - repeating.FirstDueUtc.Ticks) /
                                TimeSpan.FromMinutes(repeating.Interval.Minutes).Ticks + 1;
                        }

                        if (cycle > lastCycle)
                        {
                            due.Add(new DueReminderOccurrence(
                                source,
                                repeating,
                                ReminderSchedule.GetScheduledUtc(repeating, nowUtc)));
                        }

                        break;
                    }
                }
            }
        }

        return due;
    }

    private static bool OracleTryGetUnresolved(
        CountdownSettings settings,
        ReminderRule rule,
        DateTimeOffset nowUtc,
        out DateTimeOffset scheduledUtc)
    {
        scheduledUtc = default;
        if (!settings.ReminderStates.TryGetValue(rule.Id, out var state) ||
            !ReminderOccurrenceKey.TryParse(state.LastDeliveredOccurrenceKey, out var delivered) ||
            !string.Equals(delivered.RuleId, rule.Id, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ReminderOccurrenceKey.TryParse(state.LastDispositionOccurrenceKey, out var disposition) &&
            string.Equals(disposition.RuleId, rule.Id, StringComparison.OrdinalIgnoreCase) &&
            disposition.ScheduledUtc >= delivered.ScheduledUtc)
        {
            return false;
        }

        if (nowUtc < delivered.ScheduledUtc)
        {
            return false;
        }

        if (state.ActiveSnooze is { } snooze && nowUtc < snooze.SnoozeUntilUtc)
        {
            return false;
        }

        scheduledUtc = delivered.ScheduledUtc;
        return true;
    }

    private static void AssertDueOccurrencesEqual(
        IReadOnlyList<DueReminderOccurrence> expected,
        IReadOnlyList<DueReminderOccurrence> actual,
        string step)
    {
        Equal(expected.Count, actual.Count, $"{step} - 到期发生项数量");
        for (var index = 0; index < expected.Count; index++)
        {
            var e = expected[index];
            var a = actual[index];
            Equal(e.SourceKind, a.SourceKind, $"{step}[{index}].SourceKind");
            Equal(e.SourceId, a.SourceId, $"{step}[{index}].SourceId");
            Equal(e.Source.DisplayText, a.Source.DisplayText, $"{step}[{index}].Source.DisplayText");
            Equal(e.Rule.Id, a.Rule.Id, $"{step}[{index}].Rule.Id");
            Equal(e.Rule.GetType(), a.Rule.GetType(), $"{step}[{index}].Rule.Type");
            Equal(e.ScheduledUtc, a.ScheduledUtc, $"{step}[{index}].ScheduledUtc");
        }
    }

    // 北京时间 2034-05-06 09:30 保存三条倒计时；投影时刻取 11:30，此时「一小时后」已到期。
    private static DesktopWorkspace FloatingProjectionWorkspace(string directory, DateTimeOffset savedUtc)
    {
        var workspace = DesktopWorkspace.Load(
            Path.Combine(directory, "settings.json"),
            new SettingsStore(clock: new SettableClock(savedUtc)));
        Applied(
            workspace,
            new SavePreferencesChange("Second", 0m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)),
            "设置秒级显示精度");
        Applied(workspace, new SaveCountdownChange(null, "一小时后", savedUtc.AddHours(1), []), "保存一小时后");
        Applied(workspace, new SaveCountdownChange(null, "五天后", savedUtc.AddDays(5), []), "保存五天后");
        Applied(workspace, new SaveCountdownChange(null, "一天后", savedUtc.AddDays(1), []), "保存一天后");
        return workspace;
    }

    private static string DescribeFloatingRows(FloatingCountdownView view) =>
        string.Join(
            " | ",
            view.Rows.Select(row => $"{row.Kind}/{row.Name}/{(row.IsPrimary ? "主" : "次")}/{row.Remaining}"));

    private static void VerifyFloatingCountdownProjectionRowsAndPrimary()
    {
        WithTemporaryDirectory(directory =>
        {
            var savedUtc = new DateTimeOffset(2034, 5, 6, 1, 30, 0, TimeSpan.Zero);
            var nowUtc = savedUtc.AddHours(2);
            var workdayEndUtc = new DateTimeOffset(2034, 5, 6, 10, 0, 0, TimeSpan.Zero);
            var workspace = FloatingProjectionWorkspace(directory, savedUtc);
            var snapshot = workspace.Snapshot;

            var cases = new (string Name, DateTimeOffset? WorkdayEndUtc, bool WorkdayComplete, string Rows, bool Completion)[]
            {
                (
                    "下班前",
                    workdayEndUtc,
                    false,
                    "WorkdayEnd/距离下班/主/0 天 06 小时 30 分钟 00 秒 | " +
                    "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒 | " +
                    "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒",
                    false),
                (
                    "下班后收尾",
                    null,
                    true,
                    "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒 | " +
                    "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒",
                    true),
                (
                    "非工作日",
                    null,
                    false,
                    "Countdown/一天后/主/0 天 22 小时 00 分钟 00 秒 | " +
                    "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒",
                    false)
            };
            foreach (var testCase in cases)
            {
                var view = FloatingCountdownProjection.Project(
                    snapshot,
                    nowUtc,
                    testCase.WorkdayEndUtc,
                    testCase.WorkdayComplete);
                Equal(testCase.Rows, DescribeFloatingRows(view), $"{testCase.Name}的悬浮行");
                Equal(testCase.Completion, view.ShowsWorkdayCompletion, $"{testCase.Name}的下班收尾");
                SequenceEqual(
                    new[] { "0 天 22 小时 00 分钟 00 秒", "4 天 22 小时 00 分钟 00 秒" },
                    view.UserRemainingTexts,
                    $"{testCase.Name}的用户倒计时剩余时间");
                Equal<string?>(null, view.EmptyStateText, $"{testCase.Name}的空态");
            }

            var completion = FloatingCountdownProjection.Project(snapshot, nowUtc, null, true);
            Equal("workday-complete:2034-05-06", completion.SignatureEntries[0], "收尾卡的签名条目");
            var allExpired = FloatingCountdownProjection.Project(snapshot, savedUtc.AddDays(6), null, false);
            Equal(0, allExpired.Rows.Count, "全部到期后的悬浮行");
            Equal<string?>("没有未到期的倒计时。", allExpired.EmptyStateText, "全部到期后的空态");
            Equal(false, allExpired.OffersClearFilter, "全部到期后的清除筛选");
        });
    }

    private static void VerifyFloatingCountdownProjectionFilterScopes()
    {
        WithTemporaryDirectory(directory =>
        {
            var savedUtc = new DateTimeOffset(2034, 5, 6, 1, 30, 0, TimeSpan.Zero);
            var nowUtc = savedUtc.AddHours(2);
            var workdayEndUtc = new DateTimeOffset(2034, 5, 6, 10, 0, 0, TimeSpan.Zero);
            var workspace = FloatingProjectionWorkspace(directory, savedUtc);
            var empty = DesktopWorkspaceFilter.Empty;
            const string userRows =
                "Countdown/一天后/主/0 天 22 小时 00 分钟 00 秒 | Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒";

            // 任意筛选约束都让距离下班与下班收尾退出；空态与清除筛选只看倒计时自己的约束。
            var cases = new (string Name, DesktopWorkspaceFilter Filter, string Rows, string? EmptyText, bool ClearFilter)[]
            {
                ("只有便签搜索", empty with { NoteSearch = "便签搜索" }, userRows, null, false),
                ("只有便签状态", empty with { NoteStatus = NoteStatusFilter.Completed }, userRows, null, false),
                ("只看无标签", empty with { UntaggedOnly = true }, userRows, null, false),
                ("选了标签", empty with { SelectedTagIds = new[] { "projection-tag" } }, string.Empty, "没有匹配的倒计时。", true),
                ("只看已到期", empty with { CountdownStatus = CountdownStatusFilter.Expired }, string.Empty, "没有匹配的倒计时。", true)
            };
            foreach (var testCase in cases)
            {
                workspace.ApplyFilter(testCase.Filter);
                var snapshot = workspace.Snapshot;
                var beforeWork = FloatingCountdownProjection.Project(snapshot, nowUtc, workdayEndUtc, false);
                Equal(testCase.Rows, DescribeFloatingRows(beforeWork), $"{testCase.Name}时的悬浮行");
                Equal(testCase.EmptyText, beforeWork.EmptyStateText, $"{testCase.Name}时的空态");
                Equal(testCase.ClearFilter, beforeWork.OffersClearFilter, $"{testCase.Name}时的清除筛选");
                Equal(
                    false,
                    FloatingCountdownProjection.Project(snapshot, nowUtc, null, true).ShowsWorkdayCompletion,
                    $"{testCase.Name}时的下班收尾");
            }

            // 现行两套口径并存：只有便签条件时距离下班已退出，倒计时空态却仍说“没有未到期”、不给清除筛选。
            workspace.ApplyFilter(empty with { NoteSearch = "便签搜索" });
            var noteOnly = FloatingCountdownProjection.Project(workspace.Snapshot, savedUtc.AddDays(6), workdayEndUtc, false);
            Equal(0, noteOnly.Rows.Count, "只有便签条件且用户倒计时全部到期时的悬浮行");
            Equal<string?>("没有未到期的倒计时。", noteOnly.EmptyStateText, "只有便签条件时的倒计时空态");
            Equal(false, noteOnly.OffersClearFilter, "只有便签条件时的清除筛选");
        });
    }

    private static void VerifyFloatingCountdownProjectionKeysAndSignature()
    {
        WithTemporaryDirectory(directory =>
        {
            var savedUtc = new DateTimeOffset(2034, 5, 6, 1, 30, 0, TimeSpan.Zero);
            var nowUtc = savedUtc.AddHours(2);
            var workdayEndUtc = new DateTimeOffset(2034, 5, 6, 10, 0, 0, TimeSpan.Zero);
            var workspace = FloatingProjectionWorkspace(directory, savedUtc);
            // 旧版用 "__workday_end__" 当距离下班的假 ID；同名 ID 的用户倒计时必须仍是普通用户行。
            Applied(
                workspace,
                new SaveCountdownChange("__workday_end__", "同名 ID 的用户倒计时", savedUtc.AddDays(3), []),
                "保存同名 ID 的用户倒计时");
            var view = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, workdayEndUtc, false);
            Equal(
                "WorkdayEnd/距离下班/主/0 天 06 小时 30 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/同名 ID 的用户倒计时/次/2 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(view),
                "同名 ID 用户倒计时的悬浮行");
            Equal(3, view.UserRemainingTexts.Count, "同名 ID 用户倒计时计入用户数量");
            Equal(view.Rows.Count, view.Rows.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count(), "行 Key 唯一");

            // 下一秒只有数字变化：签名条目不变；距离下班出现或消失、收尾卡出现都改签名。
            var nextSecond = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc.AddSeconds(1), workdayEndUtc, false);
            SequenceEqual(view.SignatureEntries, nextSecond.SignatureEntries, "下一秒的签名条目");
            Equal(
                false,
                view.SignatureEntries.SequenceEqual(
                    FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, false).SignatureEntries),
                "距离下班消失后的签名条目");
            Equal(
                false,
                FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, false).SignatureEntries.SequenceEqual(
                    FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, true).SignatureEntries),
                "下班收尾出现后的签名条目");
        });
    }

    private static void VerifyReminderRulePreviewBuilderAndPlainErrors()
    {
        var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
        var targetUtc = nowUtc.AddDays(5);
        var date = new DateTime(2038, 7, 9);

        // 1. Once (including past time so live preview stays informative before save validation)
        var onceBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Once,
                date,
                9,
                30,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc),
            out var onceRule);
        Equal(true, onceBuilt, "一次规则草稿生成预览规则");
        Equal(
            new DateTimeOffset(2038, 7, 9, 1, 30, 0, TimeSpan.Zero),
            ((AbsoluteOnceReminderRule)onceRule!).ScheduledUtc,
            "一次预览规则使用北京时间转 UTC");

        // 2. Fixed interval preset & custom + invalid custom
        var customBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Repeating,
                date,
                10,
                15,
                ReminderIntervalSelection.Custom,
                "45",
                nowUtc),
            out var customRule);
        Equal(true, customBuilt, "固定间隔自定义分钟生成预览规则");
        Equal(45, ((FixedIntervalReminderRule)customRule!).Interval.Minutes, "固定间隔自定义预览分钟数");
        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.Repeating,
                    date,
                    10,
                    15,
                    ReminderIntervalSelection.Custom,
                    "0",
                    nowUtc),
                out _),
            "非法自定义间隔不生成预览规则");

        // 3. Countdown relative valid & invalid
        var relativeBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.CountdownRelative,
                null,
                -1,
                -1,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                targetUtc,
                "15"),
            out var relativeRule);
        Equal(true, relativeBuilt, "倒计时相对草稿生成预览规则");
        Equal(15, ((CountdownRelativeReminderRule)relativeRule!).OffsetMinutesBefore, "倒计时相对预览提前分钟");
        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.CountdownRelative,
                    null,
                    -1,
                    -1,
                    ReminderIntervalSelection.ThirtyMinutes,
                    string.Empty,
                    nowUtc,
                    null,
                    "15"),
                out _),
            "缺少倒计时目标时不生成相对预览规则");
        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.CountdownRelative,
                    null,
                    -1,
                    -1,
                    ReminderIntervalSelection.ThirtyMinutes,
                    string.Empty,
                    nowUtc,
                    targetUtc,
                    "5256001"),
                out _),
            "越界提前分钟不生成相对预览规则");

        // 4. Calendar Daily / Weekly (normalized weekday order) / Monthly / Yearly + invalid cases
        var weeklyBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                9,
                0,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: CalendarFrequency.Weekly,
                CalendarInterval: "1",
                CalendarWeekdays: [DayOfWeek.Thursday, DayOfWeek.Monday]),
            out var weeklyRule);
        Equal(true, weeklyBuilt, "按周日历草稿生成预览规则");
        var weeklyCalendar = (CalendarReminderRule)weeklyRule!;
        Equal(CalendarFrequency.Weekly, weeklyCalendar.Frequency, "按周预览频率");
        Equal(1, weeklyCalendar.Interval, "按周预览周期数");
        Equal(new TimeOnly(9, 0), weeklyCalendar.LocalTime, "按周预览时刻");
        SequenceEqual(
            new[] { DayOfWeek.Monday, DayOfWeek.Thursday },
            ((WeeklyCalendarSelector)weeklyCalendar.Selector).Weekdays,
            "按周预览星期顺序按周一到周日规范化");

        var yearlyLastBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                8,
                45,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: CalendarFrequency.Yearly,
                CalendarInterval: "2",
                CalendarMonth: "2",
                CalendarDay: "1",
                CalendarLastDay: true),
            out var yearlyRule);
        Equal(true, yearlyLastBuilt, "按年最后一天草稿生成预览规则");
        var yearlyCalendar = (CalendarReminderRule)yearlyRule!;
        Equal(2, ((YearlyCalendarSelector)yearlyCalendar.Selector).Month, "按年预览月份");
        Equal(true, ((YearlyCalendarSelector)yearlyCalendar.Selector).LastDay, "按年预览最后一天");

        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.Calendar,
                    date,
                    9,
                    0,
                    ReminderIntervalSelection.ThirtyMinutes,
                    string.Empty,
                    nowUtc,
                    CalendarFrequency: CalendarFrequency.Weekly,
                    CalendarInterval: "1",
                    CalendarWeekdays: []),
                out _),
            "按周未选星期不生成预览规则");
        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.Calendar,
                    date,
                    9,
                    0,
                    ReminderIntervalSelection.ThirtyMinutes,
                    string.Empty,
                    nowUtc,
                    CalendarFrequency: CalendarFrequency.Daily,
                    CalendarInterval: "0"),
                out _),
            "每隔几个周期为 0 不生成预览规则");

        // 5. Everyday Chinese validation error strings without jargon terms (and failed saves do not consume GUIDs)
        var singleGuid = Guid.Parse("77777777-0323-0000-0000-000000000000");
        var editing = new ReminderRuleEditing(new FixedGuidSource(singleGuid));
        var badInterval = editing.SaveRule(
            [],
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                9,
                0,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: CalendarFrequency.Daily,
                CalendarInterval: "0"));
        Equal(false, badInterval.Succeeded, "非法周期数被拒绝");
        Equal(ReminderRuleEditingErrorTarget.CalendarInterval, badInterval.ErrorTarget, "非法周期数错误目标");
        Equal("每隔几个周期必须是 1 到 999。", badInterval.Error, "非法周期数错误改用日常说法");

        var badFrequency = editing.SaveRule(
            [],
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                9,
                0,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: (CalendarFrequency)99,
                CalendarInterval: "1"));
        Equal(false, badFrequency.Succeeded, "不支持的重复周期被拒绝");
        Equal(ReminderRuleEditingErrorTarget.CalendarSelector, badFrequency.ErrorTarget, "不支持的重复周期错误目标");
        Equal("请选择支持的重复周期。", badFrequency.Error, "不支持的重复周期错误改用日常说法");

        var savedAfterFailures = editing.SaveRule(
            [],
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                9,
                0,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: CalendarFrequency.Daily,
                CalendarInterval: "1"));
        Equal(true, savedAfterFailures.Succeeded, "校验失败不消耗 GuidSource，随后保存成功");
        Equal(singleGuid.ToString("N"), savedAfterFailures.Rules.Single().Id, "失败后首次成功保存拿到首个规则 ID");
    }

    private static void VerifyCountdownRemainingProjectionAllPrecisionsAndZeroDayBoundaries()
    {
        static string DescribeParts(IReadOnlyList<RemainingPart> parts) =>
            string.Join(",", parts.Select(static p => $"{p.Value}{p.BlockUnit}"));

        var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 0, 0, TimeSpan.Zero);

        // 1. Expired boundaries across all precisions & both omitZeroDays modes.
        foreach (var delta in new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(-1), TimeSpan.FromHours(-5) })
        {
            foreach (var precision in new[] { "Day", "Hour", "Minute", "Second", "Unknown" })
            {
                foreach (var omitZeroDays in new[] { false, true })
                {
                    var projected = CountdownFormatting.ProjectRemaining(nowUtc + delta, nowUtc, precision, omitZeroDays);
                    Equal(true, projected.IsExpired, $"到期判定 delta={delta} precision={precision} omit={omitZeroDays}");
                    Equal("已到期", projected.Text, $"到期文本 delta={delta} precision={precision}");
                    Equal(CountdownFormatting.FormatRemaining(nowUtc + delta, nowUtc, precision), projected.Text, "FormatRemaining 与 ProjectRemaining.Text 一致");
                    Equal(0, projected.Parts.Count, "到期无完整分段");
                    Equal(0, projected.BlockParts.Count, "到期无分格分段");
                    Equal<string?>("已到期", projected.BlockFallbackText, "到期分格回退文案");
                    Equal("\u0000已到期", projected.ShapeKey, "到期形状键");
                }
            }
        }

        // 2. Sub-second positive boundary (+500ms) across all 4 display precisions.
        var halfSecondUtc = nowUtc.AddMilliseconds(500);
        var subSecondExpectations = new (string Precision, string Text, string MainBlocks, string FloatingBlocks, string? FloatingFallback)[]
        {
            ("Day",    "0 天",                        "0天",                "",                "少于 1 天"),
            ("Hour",   "0 天 00 小时",                 "0天,00时",           "00时",            null),
            ("Minute", "0 天 00 小时 00 分钟",          "0天,00时,00分",      "00时,00分",       null),
            ("Second", "0 天 00 小时 00 分钟 00 秒",    "0天,00时,00分,00秒", "00时,00分,00秒",  null),
            ("Custom", "0 天 00 小时 00 分钟 00 秒",    "0天,00时,00分,00秒", "00时,00分,00秒",  null)
        };
        foreach (var item in subSecondExpectations)
        {
            var main = CountdownFormatting.ProjectRemaining(halfSecondUtc, nowUtc, item.Precision, omitZeroDays: false);
            var floating = CountdownFormatting.ProjectRemaining(halfSecondUtc, nowUtc, item.Precision, omitZeroDays: true);
            Equal(false, main.IsExpired, $"+500ms 未到期 ({item.Precision})");
            Equal(item.Text, main.Text, $"+500ms 完整文本 ({item.Precision})");
            Equal(item.Text, floating.Text, $"+500ms 悬浮完整文本 ({item.Precision})");
            Equal(item.Text, CountdownFormatting.FormatRemaining(halfSecondUtc, nowUtc, item.Precision), $"+500ms FormatRemaining ({item.Precision})");
            Equal(item.MainBlocks, DescribeParts(main.BlockParts), $"+500ms 管理窗分格 ({item.Precision})");
            Equal<string?>(null, main.BlockFallbackText, $"+500ms 管理窗无回退文案 ({item.Precision})");
            Equal(item.FloatingBlocks, DescribeParts(floating.BlockParts), $"+500ms 悬浮窗分格 ({item.Precision})");
            Equal(item.FloatingFallback, floating.BlockFallbackText, $"+500ms 悬浮窗回退文案 ({item.Precision})");
        }

        // 3. Zero-day boundary crossing: 1d 00:00:00 -> 0d 23:59:59 across all precisions.
        var oneDay = TimeSpan.FromDays(1);
        var justUnderOneDay = oneDay - TimeSpan.FromSeconds(1);
        foreach (var precision in new[] { "Day", "Hour", "Minute", "Second" })
        {
            var mainAtOne = CountdownFormatting.ProjectRemaining(oneDay, precision, omitZeroDays: false);
            var floatAtOne = CountdownFormatting.ProjectRemaining(oneDay, precision, omitZeroDays: true);
            Equal(DescribeParts(mainAtOne.BlockParts), DescribeParts(floatAtOne.BlockParts), $"1 天时双窗分格一致 ({precision})");
            Equal(mainAtOne.ShapeKey, floatAtOne.ShapeKey, $"1 天时双窗形状键一致 ({precision})");

            var mainAtZero = CountdownFormatting.ProjectRemaining(justUnderOneDay, precision, omitZeroDays: false);
            var floatAtZero = CountdownFormatting.ProjectRemaining(justUnderOneDay, precision, omitZeroDays: true);
            Equal(mainAtOne.ShapeKey, mainAtZero.ShapeKey, $"管理窗 1->0 天不省略天分格、形状键不变 ({precision})");
            Equal(false, string.Equals(floatAtOne.ShapeKey, floatAtZero.ShapeKey, StringComparison.Ordinal),
                $"悬浮窗 1->0 天省略天分格导致形状键变化 ({precision})");
            if (precision == "Day")
            {
                Equal(0, floatAtZero.BlockParts.Count, "天精度 0 天无分格");
                Equal<string?>("少于 1 天", floatAtZero.BlockFallbackText, "天精度 0 天回退为少于 1 天");
            }
            else
            {
                Equal(false, floatAtZero.BlockParts.Any(static p => p.Unit == RemainingPartUnit.Day), $"悬浮窗 {precision} 不含 0 天分格");
                Equal<string?>(null, floatAtZero.BlockFallbackText, $"悬浮窗 {precision} 仍有非空分格无回退");
            }
        }

        // 4. Multi-digit day rollover & extreme 2,000,000 days.
        var hundredDays = CountdownFormatting.ProjectRemaining(TimeSpan.FromDays(100), "Second", omitZeroDays: true);
        var ninetyNineA = CountdownFormatting.ProjectRemaining(TimeSpan.FromDays(99) + TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59), "Second", omitZeroDays: true);
        var ninetyNineB = CountdownFormatting.ProjectRemaining(TimeSpan.FromDays(99) + TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(58), "Second", omitZeroDays: true);
        Equal(false, string.Equals(hundredDays.ShapeKey, ninetyNineA.ShapeKey, StringComparison.Ordinal), "100 天到 99 天位数变化改变形状键");
        Equal(ninetyNineA.ShapeKey, ninetyNineB.ShapeKey, "同位数秒变化保持形状键不变");

        var extreme = CountdownFormatting.ProjectRemaining(TimeSpan.FromDays(2_000_000), "Second", omitZeroDays: true);
        Equal("2000000 天 00 小时 00 分钟 00 秒", extreme.Text, "两百万天文本格式");
        Equal(2_000_000L, extreme.Parts[0].NumericValue, "两百万天数值");
        Equal("2000000天,00时,00分,00秒", DescribeParts(extreme.BlockParts), "两百万天分格");

        // 5. FloatingCountdownProjection carries structured omitZeroDays=true projection directly.
        WithTemporaryDirectory(directory =>
        {
            var workspace = FloatingProjectionWorkspace(directory, nowUtc);
            var workdayEndUtc = nowUtc.AddHours(6).AddMinutes(30);
            var view = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, workdayEndUtc, false);
            var workdayRow = view.Rows[0];
            Equal("0 天 06 小时 30 分钟 00 秒", workdayRow.Remaining, "悬浮投影完整文本保留 0 天");
            Equal("06时,30分,00秒", DescribeParts(workdayRow.RemainingProjection.BlockParts), "悬浮投影结构化分格省略 0 天");
            Equal(workdayRow.Remaining, workdayRow.RemainingProjection.Text, "悬浮投影文本与结构化投影一致");
        });
    }

    private static void VerifyNoteReminderSummaryProjectionUnifiesManagerAndFloatingViews()
    {
        // Beijing 2026-07-19 10:00:00 = UTC 2026-07-19 02:00:00
        var nowUtc = new DateTimeOffset(2026, 7, 19, 2, 0, 0, TimeSpan.Zero);
        var settings = CountdownSettings.Empty;

        // 1. No reminder rules.
        var plainNote = new NoteRecord("n-plain", "无提醒便签", "2026-07-19", false, Array.Empty<string>(), Array.Empty<ReminderRule>());
        var plainMain = ReminderSchedule.ProjectNoteReminderSummary(settings, plainNote, nowUtc, NoteReminderSummaryStyle.ManagerDetail);
        var plainFloat = ReminderSchedule.ProjectNoteReminderSummary(settings, plainNote, nowUtc, NoteReminderSummaryStyle.FloatingNextDue);
        Equal(string.Empty, plainMain.Text, "无规则管理摘要为空");
        Equal(string.Empty, plainFloat.Text, "无规则悬浮摘要为空");
        Equal(0, plainFloat.UpcomingDueUtcs.Count, "无规则无下次到期");
        Equal<DateTimeOffset?>(null, plainFloat.NextRefreshAtUtc, "无规则无刷新时刻");

        // 2. Single AbsoluteOnce: pending active, past-pending, handled active, handled completed, pending completed.
        var onceFutureUtc = new DateTimeOffset(2026, 7, 19, 10, 0, 0, TimeSpan.Zero); // 7 月 19 日 18:00
        var onceRule = new AbsoluteOnceReminderRule("r-once", onceFutureUtc);
        var onceNote = new NoteRecord("n-once", "一次便签", "2026-07-19", false, Array.Empty<string>(), [onceRule]);
        var onceMain = ReminderSchedule.ProjectNoteReminderSummary(settings, onceNote, nowUtc, NoteReminderSummaryStyle.ManagerDetail);
        var onceFloat = ReminderSchedule.ProjectNoteReminderSummary(settings, onceNote, nowUtc, NoteReminderSummaryStyle.FloatingNextDue);
        Equal("一次提醒 7 月 19 日 18:00", onceMain.Text, "未处理一次提醒管理摘要");
        Equal("下次提醒：7 月 19 日 18:00", onceFloat.Text, "未处理一次提醒悬浮摘要");
        Equal<DateTimeOffset?>(onceFutureUtc, onceFloat.NextRefreshAtUtc, "未来一次提醒缓存刷新时刻");

        var oncePastFloat = ReminderSchedule.ProjectNoteReminderSummary(settings, onceNote, onceFutureUtc.AddMinutes(5), NoteReminderSummaryStyle.FloatingNextDue);
        Equal("下次提醒：7 月 19 日 18:00", oncePastFloat.Text, "已到期未处理一次提醒仍显示原时刻");
        Equal<DateTimeOffset?>(null, oncePastFloat.NextRefreshAtUtc, "已到期未处理一次提醒无未来刷新时刻");

        var handledSettings = settings with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [onceRule.Id] = new ReminderRuleState(onceRule.Id, onceFutureUtc, null)
            }
        };
        Equal("已提醒", ReminderSchedule.ProjectNoteReminderSummary(handledSettings, onceNote, nowUtc, NoteReminderSummaryStyle.ManagerDetail).Text, "已处理一次提醒管理摘要");
        Equal("已提醒", ReminderSchedule.ProjectNoteReminderSummary(handledSettings, onceNote with { IsCompleted = true }, nowUtc, NoteReminderSummaryStyle.ManagerDetail).Text, "已完成且已处理一次提醒优先显示已提醒");
        var handledFloat = ReminderSchedule.ProjectNoteReminderSummary(handledSettings, onceNote, nowUtc, NoteReminderSummaryStyle.FloatingNextDue);
        Equal(string.Empty, handledFloat.Text, "已处理一次提醒悬浮摘要为空");
        Equal(0, handledFloat.UpcomingDueUtcs.Count, "已处理一次提醒无待触发时刻");

        var completedOnceMain = ReminderSchedule.ProjectNoteReminderSummary(settings, onceNote with { IsCompleted = true }, nowUtc, NoteReminderSummaryStyle.ManagerDetail);
        var completedOnceFloat = ReminderSchedule.ProjectNoteReminderSummary(settings, onceNote with { IsCompleted = true }, nowUtc, NoteReminderSummaryStyle.FloatingNextDue);
        Equal("一次提醒 7 月 19 日 18:00（已暂停）", completedOnceMain.Text, "已完成一次提醒管理摘要带已暂停");
        Equal(string.Empty, completedOnceFloat.Text, "已完成一次提醒悬浮摘要为空");

        // 3. Single FixedInterval: active before/after first due, and completed.
        var repeatFirstUtc = new DateTimeOffset(2026, 7, 19, 10, 15, 0, TimeSpan.Zero); // 7 月 19 日 18:15
        var repeatRule = new FixedIntervalReminderRule("r-rep", repeatFirstUtc, new ReminderInterval(15));
        var repeatNote = new NoteRecord("n-rep", "周期便签", "2026-07-19", false, Array.Empty<string>(), [repeatRule]);
        var repBeforeMain = ReminderSchedule.ProjectNoteReminderSummary(settings, repeatNote, nowUtc, NoteReminderSummaryStyle.ManagerDetail);
        var repBeforeFloat = ReminderSchedule.ProjectNoteReminderSummary(settings, repeatNote, nowUtc, NoteReminderSummaryStyle.FloatingNextDue);
        Equal("下次 7 月 19 日 18:15 · 每 15 分钟", repBeforeMain.Text, "周期提醒首轮管理摘要");
        Equal("下次提醒：7 月 19 日 18:15", repBeforeFloat.Text, "周期提醒首轮悬浮摘要");
        Equal<DateTimeOffset?>(repeatFirstUtc, repBeforeFloat.NextRefreshAtUtc, "周期提醒首轮刷新时刻");

        var repAfterFloat = ReminderSchedule.ProjectNoteReminderSummary(settings, repeatNote, repeatFirstUtc, NoteReminderSummaryStyle.FloatingNextDue);
        Equal("下次提醒：7 月 19 日 18:30", repAfterFloat.Text, "到达周期时刻后悬浮摘要推进到下一周期");
        Equal("下次 7 月 19 日 18:30 · 每 15 分钟",
            ReminderSchedule.ProjectNoteReminderSummary(settings, repeatNote, repeatFirstUtc, NoteReminderSummaryStyle.ManagerDetail).Text,
            "到达周期时刻后管理摘要推进到下一周期");
        Equal("每 15 分钟（已暂停）",
            ReminderSchedule.ProjectNoteReminderSummary(settings, repeatNote with { IsCompleted = true }, nowUtc, NoteReminderSummaryStyle.ManagerDetail).Text,
            "已完成周期提醒管理摘要");

        // 4. Single CalendarReminderRule: active & completed.
        var calRule = new CalendarReminderRule("r-cal", CalendarFrequency.Daily, 1, new DateOnly(2026, 7, 19), new TimeOnly(21, 0), new DailyCalendarSelector());
        var calNote = new NoteRecord("n-cal", "日历便签", "2026-07-19", false, Array.Empty<string>(), [calRule]);
        var calMain = ReminderSchedule.ProjectNoteReminderSummary(settings, calNote, nowUtc, NoteReminderSummaryStyle.ManagerDetail);
        var calFloat = ReminderSchedule.ProjectNoteReminderSummary(settings, calNote, nowUtc, NoteReminderSummaryStyle.FloatingNextDue);
        Equal("下次 7 月 19 日 21:00 · 日历重复", calMain.Text, "日历重复管理摘要");
        Equal("下次提醒：7 月 19 日 21:00", calFloat.Text, "日历重复悬浮摘要");
        Equal("日历重复（已暂停）",
            ReminderSchedule.ProjectNoteReminderSummary(settings, calNote with { IsCompleted = true }, nowUtc, NoteReminderSummaryStyle.ManagerDetail).Text,
            "已完成日历重复管理摘要");

        // 5. Multiple rules: unsorted input, past-pending + handled + future rules, verify chronological order & NextRefreshAtUtc.
        var pastOnceUtc = new DateTimeOffset(2026, 7, 19, 1, 30, 0, TimeSpan.Zero); // 7 月 19 日 09:30 (<= nowUtc 10:00)
        var pastOnce = new AbsoluteOnceReminderRule("r-m-past", pastOnceUtc);
        var handledOnceUtc = new DateTimeOffset(2026, 7, 19, 0, 30, 0, TimeSpan.Zero);
        var handledOnce = new AbsoluteOnceReminderRule("r-m-handled", handledOnceUtc);
        var multiNote = new NoteRecord("n-multi", "多规则便签", "2026-07-19", false, Array.Empty<string>(),
            [calRule, repeatRule, handledOnce, pastOnce]);
        var multiSettings = settings with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [handledOnce.Id] = new ReminderRuleState(handledOnce.Id, handledOnceUtc, null)
            }
        };
        var multiMain = ReminderSchedule.ProjectNoteReminderSummary(multiSettings, multiNote, nowUtc, NoteReminderSummaryStyle.ManagerDetail);
        var multiFloat = ReminderSchedule.ProjectNoteReminderSummary(multiSettings, multiNote, nowUtc, NoteReminderSummaryStyle.FloatingNextDue);
        Equal("下次 7 月 19 日 09:30 · 4 条提醒", multiMain.Text, "多规则管理摘要取最早未处理到期与总规则数");
        Equal("下次提醒：7 月 19 日 09:30、7 月 19 日 18:15、7 月 19 日 21:00", multiFloat.Text, "多规则悬浮摘要按时间升序排列且排除已处理规则");
        Equal(3, multiFloat.UpcomingDueUtcs.Count, "多规则待到期数量排除已处理项");
        Equal<DateTimeOffset?>(repeatFirstUtc, multiFloat.NextRefreshAtUtc, "多规则刷新时刻跳过已过期未处理项、取严格晚于当前的最近项");

        // All rules handled in multi-rule note & completed multi-rule note.
        var allHandledMultiNote = new NoteRecord("n-multi-done", "全处理多规则", "2026-07-19", false, Array.Empty<string>(),
            [handledOnce, onceRule]);
        var allHandledSettings = settings with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [handledOnce.Id] = new ReminderRuleState(handledOnce.Id, handledOnceUtc, null),
                [onceRule.Id] = new ReminderRuleState(onceRule.Id, onceFutureUtc, null)
            }
        };
        Equal("2 条提醒",
            ReminderSchedule.ProjectNoteReminderSummary(allHandledSettings, allHandledMultiNote, nowUtc, NoteReminderSummaryStyle.ManagerDetail).Text,
            "全部已处理的多规则管理摘要省略下次时间");
        Equal(string.Empty,
            ReminderSchedule.ProjectNoteReminderSummary(allHandledSettings, allHandledMultiNote, nowUtc, NoteReminderSummaryStyle.FloatingNextDue).Text,
            "全部已处理的多规则悬浮摘要为空");
        Equal("2 条提醒（已暂停）",
            ReminderSchedule.ProjectNoteReminderSummary(settings, allHandledMultiNote with { IsCompleted = true }, nowUtc, NoteReminderSummaryStyle.ManagerDetail).Text,
            "已完成多规则管理摘要带已暂停");
    }
}
