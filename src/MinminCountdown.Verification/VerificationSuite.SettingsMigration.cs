using System.Text;
using System.Text.Json;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
{
    private static void VerifySchemaMigration(int version, string json)
    {
        var guidSource = new FixedGuidSource(Guid.Parse("11111111-2222-3333-4444-555555555555"));
        var result = SettingsContract.Deserialize(
            json,
            guidSource,
            migrationUtc: new DateTimeOffset(2031, 9, 10, 2, 16, 0, TimeSpan.Zero));

        Equal(version, result.SourceSchemaVersion, "来源 schema 版本");
        Equal(version != SettingsSchema.CurrentVersion, result.Migrated, "迁移标志");
        Equal(CountdownOrderMode.ByDeadline, result.Settings.CountdownOrderMode, $"v{version} 迁移默认排序模式");
        Equal(0, result.Settings.CustomCountdownOrderIds.Count, $"v{version} 迁移默认自定义顺序为空");
        var canonicalJson = SettingsContract.SerializeCanonical(result.Settings);
        using var canonical = JsonDocument.Parse(canonicalJson);
        Equal(11, canonical.RootElement.GetProperty("schemaVersion").GetInt32(), "规范 schema 版本");
        Equal(
            SettingsSchema.ChinaStandardTimeZoneId,
            canonical.RootElement.GetProperty("timeZoneId").GetString(),
            "规范时区");
        Equal("ByDeadline", canonical.RootElement.GetProperty("countdownOrderMode").GetString(), $"v{version} 规范排序模式");
        Equal(0, canonical.RootElement.GetProperty("customCountdownOrderIds").GetArrayLength(), $"v{version} 规范自定义列表");

        var expectedCountdown = version switch
        {
            1 => new ExpectedCountdown(
                "11111111222233334444555555555555",
                "我的倒计时",
                "2030-01-02T03:04:05.0000000+00:00",
                []),
            2 => new ExpectedCountdown(
                "countdown-v2",
                "版本二倒计时",
                "2030-02-03T04:05:06.0000000+00:00",
                []),
            3 => new ExpectedCountdown(
                "countdown-v3",
                "版本三倒计时",
                "2030-03-04T05:06:07.0000000+00:00",
                []),
            4 => new ExpectedCountdown(
                "countdown-v4",
                "版本四倒计时",
                "2030-04-05T06:07:08.0000000+00:00",
                []),
            5 => new ExpectedCountdown(
                "countdown-v5",
                "版本五倒计时",
                "2030-05-06T07:08:09.0000000+00:00",
                ["tag-work"]),
            6 => new ExpectedCountdown(
                "countdown-v6",
                "版本六倒计时",
                "2030-06-07T08:09:10.0000000+00:00",
                []),
            7 => new ExpectedCountdown(
                "countdown-v7",
                "版本七倒计时",
                "2030-07-08T09:10:11.0000000+00:00",
                ["tag-focus"]),
            8 => new ExpectedCountdown(
                "countdown-v8",
                "版本八倒计时",
                "2030-08-09T10:11:12.0000000+00:00",
                ["tag-focus"]),
            9 => new ExpectedCountdown(
                "countdown-v9",
                "版本九倒计时",
                "2031-09-10T11:12:13.0000000+00:00",
                []),
            10 => new ExpectedCountdown(
                "countdown-v10",
                "版本十倒计时",
                "2032-10-11T12:13:14.0000000+00:00",
                []),
            _ => throw new VerificationException($"测试不支持 schema v{version}。")
        };
        VerifyCountdown(result.Settings.Countdowns.Single(), expectedCountdown, version);
        VerifyPreferences(result.Settings.Preferences, version);
        VerifyNotesAndTags(result.Settings, version);

        var canonicalReload = SettingsContract.Deserialize(canonicalJson);
        Equal(11, canonicalReload.SourceSchemaVersion, $"v{version} canonical reload schema");
        Equal(false, canonicalReload.Migrated, $"v{version} canonical reload 迁移标志");
        Equal(CountdownOrderMode.ByDeadline, canonicalReload.Settings.CountdownOrderMode, $"v{version} canonical reload 排序模式");
        Equal(0, canonicalReload.Settings.CustomCountdownOrderIds.Count, $"v{version} canonical reload 自定义顺序");
        VerifyCountdown(canonicalReload.Settings.Countdowns.Single(), expectedCountdown, version);
        VerifyPreferences(canonicalReload.Settings.Preferences, version);
        VerifyNotesAndTags(canonicalReload.Settings, version);
    }

    private static void VerifyCountdown(
        CountdownRecord actual,
        ExpectedCountdown expected,
        int version)
    {
        Equal(expected.Id, actual.Id, $"v{version} 倒计时 ID");
        Equal(expected.Name, actual.Name, $"v{version} 倒计时名称");
        Equal(
            DateTimeOffset.Parse(expected.TargetUtc).ToUniversalTime(),
            actual.TargetUtc,
            $"v{version} 倒计时 UTC 截止时间");
        SequenceEqual(expected.TagIds, actual.TagIds, $"v{version} 倒计时标签关联");
    }

    private static void VerifyPreferences(CountdownPreferences actual, int version)
    {
        var expected = version switch
        {
            1 or 2 => new ExpectedPreferences("Second", 0m, "09:00", "18:00"),
            3 => new ExpectedPreferences("Minute", 12345.67m, "08:30", "17:45"),
            4 => new ExpectedPreferences("Hour", 8800m, "09:00", "18:00"),
            5 => new ExpectedPreferences("Second", 10000m, "09:15", "18:15"),
            6 => new ExpectedPreferences("Day", 15000m, "08:00", "17:00"),
            7 => new ExpectedPreferences("Second", 20000.50m, "09:00", "18:30"),
            8 or 9 => new ExpectedPreferences("Second", 20000.50m, "09:00", "18:30"),
            10 => new ExpectedPreferences("Minute", 18000m, "08:30", "17:30"),
            _ => throw new VerificationException($"测试不支持 schema v{version}。")
        };
        Equal(expected.DisplayPrecision, actual.DisplayPrecision, $"v{version} 显示精度");
        Equal(expected.MonthlySalary, actual.MonthlySalary, $"v{version} 月薪");
        Equal(TimeSpan.Parse(expected.WorkStart), actual.WorkStart, $"v{version} 上班时间");
        Equal(TimeSpan.Parse(expected.WorkEnd), actual.WorkEnd, $"v{version} 下班时间");
    }

    private static void VerifyNotesAndTags(CountdownSettings actual, int version)
    {
        if (version == 10)
        {
            var note = actual.Notes.Single();
            Equal("note-v10", note.Id, "v10 便签 ID");
            Equal("版本十便签", note.Text, "v10 便签正文");
            Equal("2032-10-11", note.Date, "v10 便签日期");
            Equal(false, note.IsCompleted, "v10 便签完成状态");
            Equal(0, note.TagIds.Count, "v10 便签空标签关联");
            Equal(2, note.ReminderRules.Count, "v10 便签提醒规则数量");
            Equal(0, actual.Tags.Count, "v10 空标签库");
            return;
        }

        if (version == 9)
        {
            Equal(4, actual.Notes.Count, "v9 便签数量");
            SequenceEqual(
                ["note-v9-none", "note-v9-pending", "note-v9-delivered", "note-v9-repeat"],
                actual.Notes.Select(static note => note.Id).ToArray(),
                "v9 便签 ID");
            Equal(true, actual.Notes.All(static note => note.TagIds.Count == 0), "v9 便签空标签关联");
            Equal(0, actual.Tags.Count, "v9 空标签库");
            return;
        }

        if (version < 4)
        {
            Equal(0, actual.Notes.Count, $"v{version} 便签数量");
        }
        else
        {
            var note = actual.Notes.Single();
            Equal($"note-v{version}", note.Id, $"v{version} 便签 ID");
            Equal($"版本{ChineseVersionName(version)}便签", note.Text, $"v{version} 便签正文");
            Equal(version == 4, note.IsCompleted, $"v{version} 便签完成状态");
            Equal(version switch
            {
                6 => "2030-06-07",
                7 => "2030-07-08",
                8 => "2030-08-09",
                _ => null
            }, note.Date, $"v{version} 便签日期");
            SequenceEqual(version switch
            {
                5 => ["tag-work"],
                6 => ["tag-life"],
                7 or 8 => ["tag-focus"],
                _ => []
            }, note.TagIds, $"v{version} 便签标签关联");
            if (version == 7)
            {
                var fixedRule = note.ReminderRules.Single() as FixedIntervalReminderRule;
                Equal(true, fixedRule is not null, "v7 迁移为固定间隔规则");
                Equal(30, fixedRule!.Interval.Minutes, "v7 提醒间隔");
                Equal(
                    DateTimeOffset.Parse("2030-07-08T01:30:00.0000000+00:00"),
                    fixedRule.FirstDueUtc,
                    "v7 提醒首次到期时刻");
            }
            else
            {
                Equal(0, note.ReminderRules.Count, $"v{version} 提醒规则数");
            }
        }

        if (version < 5)
        {
            Equal(0, actual.Tags.Count, $"v{version} 标签数量");
            return;
        }

        var tag = actual.Tags.Single();
        var expectedTag = version switch
        {
            5 => new TagRecord("tag-work", "工作", "#FF8A70"),
            6 => new TagRecord("tag-life", "生活", null),
            7 or 8 => new TagRecord("tag-focus", "专注", "#FFD36B"),
            _ => throw new VerificationException($"测试不支持 schema v{version}。")
        };
        Equal(expectedTag.Id, tag.Id, $"v{version} 标签 ID");
        Equal(expectedTag.Name, tag.Name, $"v{version} 标签名称");
        Equal(expectedTag.Color, tag.Color, $"v{version} 标签颜色");
    }

    private static string ChineseVersionName(int version)
    {
        return version switch
        {
            4 => "四",
            5 => "五",
            6 => "六",
            7 => "七",
            8 => "八",
            _ => throw new VerificationException($"没有 schema v{version} 的中文名称。")
        };
    }

    private static void VerifyLegacyThemePreferenceDefaultsToAuto()
    {
        foreach (var fixture in SettingsFixtures.AllVersions)
        {
            var loaded = SettingsContract.Deserialize(fixture.Json);
            var expected = fixture.Version switch
            {
                9 => ThemePreferenceMode.Night,
                10 => ThemePreferenceMode.Day,
                _ => ThemePreferenceMode.Auto
            };
            Equal(expected, loaded.Settings.Preferences.ThemePreference, $"v{fixture.Version} 主题偏好");
            using var canonical = JsonDocument.Parse(SettingsContract.SerializeCanonical(loaded.Settings));
            Equal(11, canonical.RootElement.GetProperty("schemaVersion").GetInt32(), $"v{fixture.Version} 规范 schema");
            Equal(expected.ToString(), canonical.RootElement.GetProperty("themePreference").GetString(), $"v{fixture.Version} 规范主题偏好");
        }
    }

    private static void VerifyAnyThemePreferenceValueLoadsWithoutError()
    {
        // 主题迁移：Auto/Night 及未知值都按日间解释，启动不报错、不丢数据。
        var settings = SettingsFixtures.VersionEleven;
        foreach (var preference in new[] { "Auto", "Day", "Night", "Nightfall", "" })
        {
            var json = SetThemePreference(settings, preference);
            var loaded = SettingsContract.Deserialize(json);
            var canonical = SettingsContract.SerializeCanonical(loaded.Settings);
            var reloaded = SettingsContract.Deserialize(canonical);
            Equal(
                SettingsContract.SerializeCanonical(reloaded.Settings),
                canonical,
                $"主题偏好 {preference} 规范化结果稳定");
        }
    }

    private static string SetThemePreference(string json, string preference)
    {
        using var document = JsonDocument.Parse(json);
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, "themePreference", StringComparison.Ordinal))
                {
                    writer.WriteString("themePreference", preference);
                }
                else
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void VerifyCanonicalVersionSevenIsStable()
    {
        var loaded = SettingsContract.Deserialize(SettingsFixtures.VersionSeven);
        var first = SettingsContract.SerializeCanonical(loaded.Settings);
        var second = SettingsContract.SerializeCanonical(SettingsContract.Deserialize(first).Settings);
        Equal(first, second, "连续规范化结果");

        using var document = JsonDocument.Parse(first);
        var root = document.RootElement;
        Equal(11, root.GetProperty("schemaVersion").GetInt32(), "schemaVersion");
        Equal(1, root.GetProperty("tags").GetArrayLength(), "标签数量");
        Equal(1, root.GetProperty("countdowns").GetArrayLength(), "倒计时数量");
        Equal(1, root.GetProperty("notes").GetArrayLength(), "便签数量");
    }

    private static void VerifyVersionSevenReminderMigration()
    {
        var loaded = SettingsContract.Deserialize(SettingsFixtures.VersionSeven);
        using var canonical = JsonDocument.Parse(SettingsContract.SerializeCanonical(loaded.Settings));
        var root = canonical.RootElement;
        Equal(11, root.GetProperty("schemaVersion").GetInt32(), "v7 提醒迁移后的 schemaVersion");
        var note = root.GetProperty("notes")[0];
        var reminder = note.GetProperty("reminderRules")[0];
        Equal("fixedInterval", reminder.GetProperty("type").GetString(), "v7 提醒迁移后的模式");
        Equal(
            "2030-07-08T01:30:00.0000000+00:00",
            reminder.GetProperty("firstDueUtc").GetString(),
            "v7 提醒迁移后的首次时间");
        Equal(30, reminder.GetProperty("intervalMinutes").GetInt32(), "v7 提醒迁移后的间隔");
        Equal("版本七便签", note.GetProperty("text").GetString(), "v7 提醒迁移后的正文");
        Equal("2030-07-08", note.GetProperty("date").GetString(), "v7 提醒迁移后的日期");
        Equal("tag-focus", note.GetProperty("tagIds")[0].GetString(), "v7 提醒迁移后的标签");
    }

    private static void VerifyVersionEightReminderBranchesAreStrict()
    {
        const string invalid =
            """
            {
              "schemaVersion": 8,
              "timeZoneId": "China Standard Time",
              "displayPrecision": "Second",
              "monthlySalary": 0,
              "workStart": "09:00",
              "workEnd": "18:00",
              "tags": [],
              "countdowns": [],
              "notes": [
                {
                  "id": "invalid-once",
                  "text": "不应携带重复间隔",
                  "date": "2031-04-06",
                  "isCompleted": false,
                  "tagIds": [],
                  "reminder": {
                    "type": "once",
                    "firstDueUtc": "2031-04-06T01:30:00.0000000+00:00",
                    "delivery": "pending",
                    "intervalMinutes": 30
                  }
                }
              ]
            }
            """;

        Throws<SettingsValidationException>(
            () => SettingsContract.Deserialize(invalid),
            "一次性提醒不能携带重复间隔");
    }

    private static void VerifyVersionNineReminderMigration()
    {
        var first = SettingsContract.SerializeCanonical(
            SettingsContract.Deserialize(SettingsFixtures.VersionNine).Settings);
        var second = SettingsContract.SerializeCanonical(
            SettingsContract.Deserialize(SettingsFixtures.VersionNine).Settings);
        Equal(first, second, "v9 重试迁移规范结果");

        using var canonical = JsonDocument.Parse(first);
        var root = canonical.RootElement;
        Equal(11, root.GetProperty("schemaVersion").GetInt32(), "v9 迁移后的 schemaVersion");
        Equal(0, root.GetProperty("countdowns")[0].GetProperty("reminderRules").GetArrayLength(), "倒计时空规则");
        var notes = root.GetProperty("notes");
        Equal(0, notes[0].GetProperty("reminderRules").GetArrayLength(), "none 迁移为空规则");
        Equal("absoluteOnce", notes[1].GetProperty("reminderRules")[0].GetProperty("type").GetString(), "pending once 规则类型");
        Equal("absoluteOnce", notes[2].GetProperty("reminderRules")[0].GetProperty("type").GetString(), "delivered once 规则类型");
        Equal("fixedInterval", notes[3].GetProperty("reminderRules")[0].GetProperty("type").GetString(), "repeat 规则类型");

        var pendingRuleId = notes[1].GetProperty("reminderRules")[0].GetProperty("id").GetString()!;
        var deliveredRuleId = notes[2].GetProperty("reminderRules")[0].GetProperty("id").GetString()!;
        var states = root.GetProperty("reminderStates");
        Equal(false, states.TryGetProperty(pendingRuleId, out _), "pending once 不创建游标");
        var deliveredState = states.GetProperty(deliveredRuleId);
        Equal(
            "2031-09-10T02:30:00.0000000+00:00",
            deliveredState.GetProperty("handledThroughUtc").GetString(),
            "delivered once 游标");
        Equal(
            $"{deliveredRuleId}|2031-09-10T02:30:00.0000000+00:00",
            deliveredState.GetProperty("lastDeliveredOccurrenceKey").GetString(),
            "delivered once occurrence key");
        Equal(
            JsonValueKind.Null,
            deliveredState.GetProperty("lastDispositionOccurrenceKey").ValueKind,
            "v9 delivered once migration does not invent disposition");
        Equal(
            JsonValueKind.Null,
            deliveredState.GetProperty("activeSnooze").ValueKind,
            "v9 delivered once migration does not invent snooze");
    }

    private static void VerifyVersionTenMigration()
    {
        var loaded = SettingsContract.Deserialize(SettingsFixtures.VersionTen);
        Equal(10, loaded.SourceSchemaVersion, "v10 来源 schema");
        Equal(true, loaded.Migrated, "v10 迁移到 v11");
        Equal(CountdownOrderMode.ByDeadline, loaded.Settings.CountdownOrderMode, "v10 迁移默认按截止时间排序");
        Equal(0, loaded.Settings.CustomCountdownOrderIds.Count, "v10 迁移自定义顺序为空");
        Equal(2, loaded.Settings.Countdowns.Single().ReminderRules.Count, "倒计时规则数量");
        Equal(2, loaded.Settings.Notes.Single().ReminderRules.Count, "便签规则数量");
        Equal(2, loaded.Settings.ReminderStates.Count, "规则状态数量");
        Equal(
            "rule-note-once|2032-10-11T01:30:00.0000000+00:00",
            loaded.Settings.ReminderStates["rule-note-once"].LastDispositionOccurrenceKey,
            "v10 处置 occurrence 往返");

        var first = SettingsContract.SerializeCanonical(loaded.Settings);
        var reloaded = SettingsContract.Deserialize(first);
        Equal(11, reloaded.SourceSchemaVersion, "v10 迁移后复读 schema 为 v11");
        Equal(false, reloaded.Migrated, "v11 复读不再迁移");
        Equal(first, SettingsContract.SerializeCanonical(reloaded.Settings), "v10 迁移后多规则规范往返");
    }

    private static void VerifyVersionElevenRoundTrip()
    {
        var defaultLoaded = SettingsContract.Deserialize(SettingsFixtures.VersionEleven);
        Equal(11, defaultLoaded.SourceSchemaVersion, "v11 默认态来源 schema");
        Equal(false, defaultLoaded.Migrated, "v11 默认态不迁移");
        Equal(CountdownOrderMode.ByDeadline, defaultLoaded.Settings.CountdownOrderMode, "v11 默认态排序模式");
        Equal(0, defaultLoaded.Settings.CustomCountdownOrderIds.Count, "v11 默认态自定义顺序为空");
        var defaultCanonical = SettingsContract.SerializeCanonical(defaultLoaded.Settings);
        Equal(
            defaultCanonical,
            SettingsContract.SerializeCanonical(SettingsContract.Deserialize(defaultCanonical).Settings),
            "v11 默认态规范往返");

        var caseInsensitiveCustomJson = SettingsFixtures.VersionElevenCustomOrder
            .Replace("\"countdownOrderMode\": \"Custom\"", "\"countdownOrderMode\": \"custom\"", StringComparison.Ordinal)
            .Replace(
                """
                  "customCountdownOrderIds": [
                    "Countdown-Later",
                    "Countdown-Sooner"
                  ]
                """,
                """
                  "customCountdownOrderIds": [
                    "countdown-later",
                    "COUNTDOWN-SOONER"
                  ]
                """,
                StringComparison.Ordinal);
        var customLoaded = SettingsContract.Deserialize(caseInsensitiveCustomJson);
        Equal(11, customLoaded.SourceSchemaVersion, "v11 自定义顺序来源 schema");
        Equal(false, customLoaded.Migrated, "v11 自定义顺序不迁移");
        Equal(CountdownOrderMode.Custom, customLoaded.Settings.CountdownOrderMode, "v11 自定义排序模式");
        SequenceEqual(
            ["Countdown-Sooner", "Countdown-Later", "Countdown-Expired"],
            customLoaded.Settings.Countdowns.Select(static record => record.Id).ToArray(),
            "基础倒计时数组保持原存储顺序不变");
        SequenceEqual(
            ["Countdown-Later", "Countdown-Sooner"],
            customLoaded.Settings.CustomCountdownOrderIds,
            "自定义倒计时顺序 ID 规范化为原倒计时 ID 拼写");

        var customCanonical = SettingsContract.SerializeCanonical(customLoaded.Settings);
        using (var doc = JsonDocument.Parse(customCanonical))
        {
            Equal(11, doc.RootElement.GetProperty("schemaVersion").GetInt32(), "v11 规范版本");
            Equal("Custom", doc.RootElement.GetProperty("countdownOrderMode").GetString(), "v11 规范排序模式拼写");
            SequenceEqual(
                ["Countdown-Later", "Countdown-Sooner"],
                doc.RootElement.GetProperty("customCountdownOrderIds").EnumerateArray().Select(static e => e.GetString()!).ToArray(),
                "v11 规范自定义顺序数组");
        }

        Equal(
            customCanonical,
            SettingsContract.SerializeCanonical(SettingsContract.Deserialize(customCanonical).Settings),
            "v11 自定义顺序规范往返");

        // 自定义模式下允许空列表（如删空全部倒计时后）及包含已到期倒计时 ID（自然到期不触发写盘）。
        var emptyCustom = CountdownSettings.Empty with
        {
            CountdownOrderMode = CountdownOrderMode.Custom,
            CustomCountdownOrderIds = Array.Empty<string>()
        };
        var emptyCustomJson = SettingsContract.SerializeCanonical(emptyCustom);
        var emptyCustomReloaded = SettingsContract.Deserialize(emptyCustomJson);
        Equal(CountdownOrderMode.Custom, emptyCustomReloaded.Settings.CountdownOrderMode, "自定义模式空列表往返");
        Equal(0, emptyCustomReloaded.Settings.CustomCountdownOrderIds.Count, "自定义模式空列表长度");

        var withExpiredId = customLoaded.Settings with
        {
            CustomCountdownOrderIds = ["Countdown-Expired", "Countdown-Later"]
        };
        var withExpiredJson = SettingsContract.SerializeCanonical(withExpiredId);
        SequenceEqual(
            ["Countdown-Expired", "Countdown-Later"],
            SettingsContract.Deserialize(withExpiredJson).Settings.CustomCountdownOrderIds,
            "自定义模式允许保留已到期倒计时 ID 实现确定性往返");
    }

    private static void VerifyVersionElevenOrderNegativeCases()
    {
        var invalidCases = new (string Name, string Json)[]
        {
            (
                "invalid-order-mode",
                SettingsFixtures.VersionEleven.Replace(
                    "\"countdownOrderMode\": \"ByDeadline\"",
                    "\"countdownOrderMode\": \"Manual\"",
                    StringComparison.Ordinal)),
            (
                "blank-order-mode",
                SettingsFixtures.VersionEleven.Replace(
                    "\"countdownOrderMode\": \"ByDeadline\"",
                    "\"countdownOrderMode\": \"\"",
                    StringComparison.Ordinal)),
            (
                "non-string-order-mode",
                SettingsFixtures.VersionEleven.Replace(
                    "\"countdownOrderMode\": \"ByDeadline\"",
                    "\"countdownOrderMode\": 1",
                    StringComparison.Ordinal)),
            (
                "missing-order-mode",
                SettingsFixtures.VersionEleven.Replace(
                    "  \"countdownOrderMode\": \"ByDeadline\",\n",
                    string.Empty,
                    StringComparison.Ordinal).Replace(
                    "  \"countdownOrderMode\": \"ByDeadline\",\r\n",
                    string.Empty,
                    StringComparison.Ordinal)),
            (
                "missing-custom-order-ids",
                SettingsFixtures.VersionEleven.Replace(
                    ",\n  \"customCountdownOrderIds\": []",
                    string.Empty,
                    StringComparison.Ordinal).Replace(
                    ",\r\n  \"customCountdownOrderIds\": []",
                    string.Empty,
                    StringComparison.Ordinal)),
            (
                "non-array-custom-order-ids",
                SettingsFixtures.VersionEleven.Replace(
                    "\"customCountdownOrderIds\": []",
                    "\"customCountdownOrderIds\": \"countdown-v11\"",
                    StringComparison.Ordinal)),
            (
                "by-deadline-with-non-empty-custom-ids",
                SettingsFixtures.VersionEleven.Replace(
                    "\"customCountdownOrderIds\": []",
                    "\"customCountdownOrderIds\": [\"countdown-v11\"]",
                    StringComparison.Ordinal)),
            (
                "custom-mode-blank-id",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "   "
                      ]
                    """,
                    StringComparison.Ordinal)),
            (
                "custom-mode-null-id",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        null
                      ]
                    """,
                    StringComparison.Ordinal)),
            (
                "custom-mode-duplicate-id",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "countdown-later"
                      ]
                    """,
                    StringComparison.Ordinal)),
            (
                "custom-mode-dangling-id",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "countdown-non-existent"
                      ]
                    """,
                    StringComparison.Ordinal)),
            (
                "v10-carrying-v11-order-fields",
                SettingsFixtures.VersionTen.Replace(
                    "\"schemaVersion\": 10,",
                    "\"schemaVersion\": 10,\n  \"countdownOrderMode\": \"ByDeadline\",\n  \"customCountdownOrderIds\": [],",
                    StringComparison.Ordinal)),
            (
                "v11-note-foreign-field",
                SettingsFixtures.VersionEleven.Replace(
                    "\"text\": \"版本十一便签\",",
                    "\"text\": \"版本十一便签\",\n      \"unexpectedField\": true,",
                    StringComparison.Ordinal))
        };

        foreach (var (name, json) in invalidCases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(json),
                $"v11 排序负例 {name}");
        }

        // Canonicalize 内存负例也必须严格拒绝
        Throws<SettingsValidationException>(
            () => SettingsContract.Canonicalize(CountdownSettings.Empty with { CountdownOrderMode = (CountdownOrderMode)99 }),
            "Canonicalize 拒绝非法枚举值");
        Throws<SettingsValidationException>(
            () => SettingsContract.Canonicalize(
                SettingsContract.Deserialize(SettingsFixtures.VersionEleven).Settings with
                {
                    CountdownOrderMode = CountdownOrderMode.ByDeadline,
                    CustomCountdownOrderIds = ["countdown-v11"]
                }),
            "Canonicalize 拒绝按截止时间模式夹带非空自定义列表");
        Throws<SettingsValidationException>(
            () => SettingsContract.Canonicalize(
                SettingsContract.Deserialize(SettingsFixtures.VersionElevenCustomOrder).Settings with
                {
                    CustomCountdownOrderIds = null!
                }),
            "Canonicalize 拒绝 null 自定义列表");
    }

    private static void VerifyVersionTenDispositionAndSnoozeRoundTrip()
    {
        var settings = SettingsContract.Deserialize(SettingsFixtures.VersionTen).Settings;
        var rule = settings.Notes.Single().ReminderRules.OfType<FixedIntervalReminderRule>().Single();
        var scheduledUtc = rule.FirstDueUtc.AddHours(2);
        var occurrenceKey = ReminderOccurrenceKey.Create(rule, scheduledUtc).ToString();
        var snoozeUntilUtc = scheduledUtc.AddMinutes(30);
        var states = settings.ReminderStates.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value,
            StringComparer.OrdinalIgnoreCase);
        states[rule.Id] = new ReminderRuleState(
            rule.Id,
            scheduledUtc,
            occurrenceKey,
            LastDispositionOccurrenceKey: null,
            new ReminderSnoozeState(occurrenceKey, scheduledUtc, snoozeUntilUtc));

        var canonical = SettingsContract.SerializeCanonical(settings with { ReminderStates = states });
        var reloaded = SettingsContract.Deserialize(canonical).Settings.ReminderStates[rule.Id];
        Equal(null, reloaded.LastDispositionOccurrenceKey, "活动稍后 occurrence 尚未处置");
        Equal(occurrenceKey, reloaded.ActiveSnooze?.OccurrenceKey, "活动稍后 occurrence key");
        Equal(scheduledUtc, reloaded.ActiveSnooze?.OriginalScheduledUtc, "活动稍后原计划 UTC");
        Equal(snoozeUntilUtc, reloaded.ActiveSnooze?.SnoozeUntilUtc, "活动稍后覆盖 UTC");
    }

    private static void VerifyVersionNineRepeatMigrationClock()
    {
        var migrationUtc = new DateTimeOffset(2031, 9, 10, 2, 16, 0, TimeSpan.Zero);
        var first = SettingsContract.Deserialize(
            SettingsFixtures.VersionNine,
            clock: new FixedClock(migrationUtc));
        var second = SettingsContract.Deserialize(
            SettingsFixtures.VersionNine,
            clock: new FixedClock(migrationUtc));
        var repeatRule = (FixedIntervalReminderRule)first.Settings.Notes[3].ReminderRules.Single();
        Equal(
            "legacy-d71c35d11bb6b27f66e7c582ef71e036a4f36314a86250d45318b5d32763ca75",
            repeatRule.Id,
            "repeat 稳定迁移 ID");
        Equal(
            repeatRule.Id,
            second.Settings.Notes[3].ReminderRules.Single().Id,
            "失败重试迁移 ID");
        Equal(
            new DateTimeOffset(2031, 9, 10, 2, 0, 0, TimeSpan.Zero),
            first.Settings.ReminderStates[repeatRule.Id].HandledThroughUtc,
            "repeat 最新已开始周期 cursor");
        Equal(
            null,
            first.Settings.ReminderStates[repeatRule.Id].LastDeliveredOccurrenceKey,
            "repeat 迁移不伪造送达 occurrence");
    }

    private static void VerifyVersionTenStrictNegativeCases()
    {
        var cases = new[]
        {
            (
                "duplicate-global-rule-id",
                SettingsFixtures.VersionTen.Replace(
                    "\"id\": \"rule-countdown-once\"",
                    "\"id\": \"rule-note-once\"",
                    StringComparison.Ordinal)),
            (
                "unknown-rule-branch",
                SettingsFixtures.VersionTen.Replace(
                    "\"type\": \"absoluteOnce\"",
                    "\"type\": \"calendar\"",
                    StringComparison.Ordinal)),
            (
                "dangling-state",
                SettingsFixtures.VersionTen.Replace(
                    "\"rule-note-once\": {",
                    "\"missing-rule\": {",
                    StringComparison.Ordinal)),
            (
                "occurrence-after-cursor",
                SettingsFixtures.VersionTen.Replace(
                    "\"handledThroughUtc\": \"2032-10-11T03:00:00.0000000+00:00\"",
                    "\"handledThroughUtc\": \"2032-10-11T02:30:00.0000000+00:00\"",
                    StringComparison.Ordinal)),
            (
                "missing-disposition-field",
                SettingsFixtures.VersionTen.Replace(
                    "\"lastDispositionOccurrenceKey\":",
                    "\"unexpectedDispositionKey\":",
                    StringComparison.Ordinal)),
            (
                "disposition-for-different-rule",
                SettingsFixtures.VersionTen.Replace(
                    "\"lastDispositionOccurrenceKey\": \"rule-note-once|2032-10-11T01:30:00.0000000+00:00\"",
                    "\"lastDispositionOccurrenceKey\": \"rule-note-repeat|2032-10-11T01:30:00.0000000+00:00\"",
                    StringComparison.Ordinal)),
            (
                "disposition-non-utc",
                SettingsFixtures.VersionTen.Replace(
                    "\"lastDispositionOccurrenceKey\": \"rule-note-once|2032-10-11T01:30:00.0000000+00:00\"",
                    "\"lastDispositionOccurrenceKey\": \"rule-note-once|2032-10-11T09:30:00.0000000+08:00\"",
                    StringComparison.Ordinal)),
            (
                "disposition-after-last-delivery",
                SettingsFixtures.VersionTen
                    .Replace(
                        "\"handledThroughUtc\": \"2032-10-11T03:00:00.0000000+00:00\"",
                        "\"handledThroughUtc\": \"2032-10-11T03:30:00.0000000+00:00\"",
                        StringComparison.Ordinal)
                    .Replace(
                        "\"lastDispositionOccurrenceKey\": null",
                        "\"lastDispositionOccurrenceKey\": \"rule-note-repeat|2032-10-11T03:30:00.0000000+00:00\"",
                        StringComparison.Ordinal))
        };

        foreach (var item in cases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(item.Item2),
                item.Item1);
        }

        var canonical = SettingsContract.Deserialize(SettingsFixtures.VersionTen).Settings;
        var note = canonical.Notes.Single();
        var once = (AbsoluteOnceReminderRule)note.ReminderRules[0];
        var duplicateSchedule = note with
        {
            ReminderRules =
            [
                once,
                new AbsoluteOnceReminderRule("different-id-same-schedule", once.ScheduledUtc)
            ]
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(canonical with { Notes = [duplicateSchedule] }),
            "duplicate-schedule");

        var countdown = canonical.Countdowns.Single();
        var nineRules = countdown with
        {
            ReminderRules = Enumerable.Range(1, 9)
                .Select(index => (ReminderRule)new AbsoluteOnceReminderRule(
                    $"rule-nine-{index}",
                    new DateTimeOffset(2032, 10, 11, 9, index, 0, TimeSpan.Zero)))
                .ToArray()
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(canonical with { Countdowns = [nineRules] }),
            "超过 8 条规则");

        foreach (var offset in new[] { -1, 5_256_001 })
        {
            var invalidRelative = countdown with
            {
                ReminderRules = [new CountdownRelativeReminderRule($"invalid-relative-{offset}", offset)]
            };
            Throws<SettingsValidationException>(
                () => SettingsContract.SerializeCanonical(canonical with { Countdowns = [invalidRelative] }),
                $"相对偏移越界 {offset}");
        }

        var relativeOnNote = note with
        {
            ReminderRules = [new CountdownRelativeReminderRule("relative-on-note", 0)]
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(canonical with { Notes = [relativeOnNote] }),
            "便签拒绝相对规则");
    }

    private static void VerifyVersionTenCursorsAlignWithOccurrences()
    {
        var rawCases = new[]
        {
            (
                "absolute-once-cursor-after-unique-occurrence",
                SettingsFixtures.VersionTen.Replace(
                    "\"handledThroughUtc\": \"2032-10-11T01:30:00.0000000+00:00\"",
                    "\"handledThroughUtc\": \"2032-10-11T01:31:00.0000000+00:00\"",
                    StringComparison.Ordinal)),
            (
                "fixed-interval-cursor-between-occurrences",
                SettingsFixtures.VersionTen.Replace(
                    "\"handledThroughUtc\": \"2032-10-11T03:00:00.0000000+00:00\"",
                    "\"handledThroughUtc\": \"2032-10-11T03:01:00.0000000+00:00\"",
                    StringComparison.Ordinal))
        };
        foreach (var item in rawCases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(item.Item2),
                item.Item1);
        }

        var settings = SettingsContract.Deserialize(SettingsFixtures.VersionTen).Settings;
        var note = settings.Notes.Single();
        var once = (AbsoluteOnceReminderRule)note.ReminderRules[0];
        var repeating = (FixedIntervalReminderRule)note.ReminderRules[1];
        foreach (var item in new[]
                 {
                     (Rule: (ReminderRule)once, Cursor: once.ScheduledUtc.AddMinutes(1)),
                     (Rule: (ReminderRule)repeating, Cursor: repeating.FirstDueUtc.AddMinutes(1))
                 })
        {
            var states = settings.ReminderStates.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value,
                StringComparer.OrdinalIgnoreCase);
            states[item.Rule.Id] = new ReminderRuleState(item.Rule.Id, item.Cursor, null);
            Throws<SettingsValidationException>(
                () => SettingsContract.SerializeCanonical(settings with { ReminderStates = states }),
                $"canonical-{item.Rule.Id}-cursor-between-occurrences");
        }

        var alignedStates = settings.ReminderStates.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value,
            StringComparer.OrdinalIgnoreCase);
        alignedStates[once.Id] = new ReminderRuleState(once.Id, once.ScheduledUtc, null);
        alignedStates[repeating.Id] = new ReminderRuleState(
            repeating.Id,
            repeating.FirstDueUtc.AddMinutes(repeating.Interval.Minutes),
            null);
        var canonical = SettingsContract.SerializeCanonical(settings with { ReminderStates = alignedStates });
        var reloaded = SettingsContract.Deserialize(canonical).Settings;
        Equal(once.ScheduledUtc, reloaded.ReminderStates[once.Id].HandledThroughUtc, "absolute once 对齐 cursor");
        Equal(
            repeating.FirstDueUtc.AddMinutes(repeating.Interval.Minutes),
            reloaded.ReminderStates[repeating.Id].HandledThroughUtc,
            "fixed interval 对齐 cursor");
    }

    private static void VerifyVersionTenIntervalJsonNumbersAreStrict()
    {
        foreach (var token in new[] { "1.0", "1e0" })
        {
            var invalid = SettingsFixtures.VersionTen.Replace(
                "\"intervalMinutes\": 60",
                $"\"intervalMinutes\": {token}",
                StringComparison.Ordinal);
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(invalid),
                $"intervalMinutes-{token}");
        }

        var valid = SettingsFixtures.VersionTen.Replace(
            "\"intervalMinutes\": 60",
            "\"intervalMinutes\": 1",
            StringComparison.Ordinal);
        var loaded = SettingsContract.Deserialize(valid).Settings;
        Equal(
            1,
            ((FixedIntervalReminderRule)loaded.Countdowns.Single().ReminderRules[1]).Interval.Minutes,
            "integer intervalMinutes");
    }

    private static void VerifyLegacyCaseInsensitiveValuesAreCanonicalized()
    {
        var lowercase = SettingsFixtures.VersionSeven
            .Replace("\"timeZoneId\": \"China Standard Time\"", "\"timeZoneId\": \"china standard time\"", StringComparison.Ordinal)
            .Replace("\"displayPrecision\": \"Second\"", "\"displayPrecision\": \"second\"", StringComparison.Ordinal);

        var loaded = SettingsContract.Deserialize(lowercase);
        Equal("Second", loaded.Settings.Preferences.DisplayPrecision, "大小写兼容的显示精度");

        using var canonical = JsonDocument.Parse(SettingsContract.SerializeCanonical(loaded.Settings));
        Equal(
            SettingsSchema.ChinaStandardTimeZoneId,
            canonical.RootElement.GetProperty("timeZoneId").GetString(),
            "规范时区拼写");
        Equal(
            "Second",
            canonical.RootElement.GetProperty("displayPrecision").GetString(),
            "规范显示精度拼写");
    }

    private static void VerifyInvalidSettingsAreRejected()
    {
        var invalidCases = new[]
        {
            ("malformed-json", "{"),
            ("unsupported-schema", """{"schemaVersion":12,"timeZoneId":"China Standard Time"}"""),
            ("wrong-time-zone", """{"schemaVersion":1,"timeZoneId":"UTC","targetUtc":"2030-01-02T03:04:05.0000000+00:00"}"""),
            (
                "duplicate-countdown-id",
                """
                {
                  "schemaVersion": 2,
                  "timeZoneId": "China Standard Time",
                  "countdowns": [
                    {"id":"same","name":"一","targetUtc":"2030-01-02T03:04:05.0000000+00:00"},
                    {"id":"same","name":"二","targetUtc":"2030-01-03T03:04:05.0000000+00:00"}
                  ]
                }
                """),
            (
                "invalid-date",
                SettingsFixtures.VersionSix.Replace("\"2030-06-07\"", "\"2030-02-30\"", StringComparison.Ordinal)),
            (
                "half-reminder",
                SettingsFixtures.VersionSeven.Replace(
                    "\"reminderStartUtc\": \"2030-07-08T01:00:00.0000000+00:00\"",
                    "\"reminderStartUtc\": null",
                    StringComparison.Ordinal))
        };

        foreach (var invalidCase in invalidCases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(invalidCase.Item2),
                invalidCase.Item1);
        }
    }

    private static void VerifyDanglingReminderStateIsRejected()
    {
        var settings = CountdownSettings.Empty with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                ["missing-rule"] = new(
                    "missing-rule",
                    new DateTimeOffset(2030, 1, 2, 3, 4, 0, TimeSpan.Zero),
                    null)
            }
        };

        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(settings),
            "悬空提醒状态");
    }
}
