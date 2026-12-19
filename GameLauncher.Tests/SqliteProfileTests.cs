using System;
using System.IO;
using System.Text.Json;
using GameLauncher.Models;
using GameLauncher.Services;
using GameLauncher.Services.Settings;
using Microsoft.Data.Sqlite;

namespace GameLauncher.Tests;

public sealed class SqliteProfileTests
{
    [Fact]
    public void Migration_UebernimmtAltenStandUndLiestBeiNeustartDieDatenbank()
    {
        WithProfile(path =>
        {
            const string legacy = """{"favorites":["steam:1"],"play_time":{"steam:1":120},"ui_settings":{"language":"de"}}""";
            File.WriteAllText(path, legacy);
            using (var service = new ConfigService(path))
            {
                Assert.Equal(120, service.Config.PlayTime["steam:1"].Seconds);
                service.Config.PlayTime["steam:1"].Seconds = 150;
                service.SaveConfigImmediate(service.Config);
            }
            Assert.Equal(legacy, File.ReadAllText(path + ".vor-sqlite.bak"));
            Assert.False(File.Exists(path));
            using var restarted = new ConfigService(path);
            Assert.Equal("de", ConfigService.GetStoredLanguageCode(path));
            Assert.Equal(150, restarted.Config.PlayTime["steam:1"].Seconds);
            Assert.Contains("steam:1", restarted.Config.Favorites);
        });
    }

    [Fact]
    public void Migration_BehaeltQuelldateiWennDatenbankNichtInstalliertWerdenKann()
    {
        WithProfile(path =>
        {
            const string legacy = """{"favorites":[],"play_time":{"steam:1":120},"ui_settings":{}}""";
            File.WriteAllText(path, legacy);
            string database = Path.ChangeExtension(path, ".db");
            Directory.CreateDirectory(database);
            Assert.True(Record.Exception(() => new ConfigService(path)) is IOException or UnauthorizedAccessException);
            Assert.Equal(legacy, File.ReadAllText(path));
            Directory.Delete(database);
            using var restarted = new ConfigService(path);
            Assert.Equal(120, restarted.Config.PlayTime["steam:1"].Seconds);
        });
    }

    [Fact]
    public void Spielzeitspeicherung_UebernimmtKeineTeilaenderungBeiTransaktionsfehler()
    {
        WithProfile(path =>
        {
            using var service = new ConfigService(path);
            var store = new SqliteProfile(service.DatabasePath);
            string before = store.Read();
            using (var connection = new SqliteConnection($"Data Source={service.DatabasePath};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TRIGGER reject_daily BEFORE INSERT ON profile
                    WHEN NEW.section = 'play_time_by_day'
                    BEGIN SELECT RAISE(ABORT, 'test'); END;
                    """;
                command.ExecuteNonQuery();
                new GameStateService(service).UpdatePlaySessions(
                    [new("steam:1", "Spiel", 120, DateTime.Today.AddHours(12), 10)]);
                service.SaveConfigImmediate(service.Config);
                Assert.Equal(before, store.Read());
                command.CommandText = "DROP TRIGGER reject_daily";
                command.ExecuteNonQuery();
            }
            service.SaveConfigImmediate(service.Config);
            using var restarted = new ConfigService(path);
            Assert.Equal(120, restarted.Config.PlayTime["steam:1"].Seconds);
            Assert.Contains("steam:1", restarted.Config.LastPlayed.Keys);
            Assert.Contains("steam:1", restarted.Config.PlayTimeByDay.Keys);
        });
    }

    private static void WithProfile(Action<string> test)
    {
        var directory = Directory.CreateTempSubdirectory("GameLauncherSqlite_");
        try { test(Path.Combine(directory.FullName, "config.json")); }
        finally { directory.Delete(recursive: true); }
    }
}
