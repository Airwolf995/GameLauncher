using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace GameLauncher.Services;

internal sealed class SqliteProfile(string path)
{
    internal const int Version = 1;

    static SqliteProfile()
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    }

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 2
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    internal static void Create(string path, string json, DateTime? lastBackup)
    {
        var profile = new SqliteProfile(path);
        using var connection = profile.Open(SqliteOpenMode.ReadWriteCreate);
        // Kleine Spielzeitänderungen sollen möglichst wenige Bytes ins Journal schreiben.
        using (var pageSize = connection.CreateCommand())
        {
            pageSize.CommandText = "PRAGMA page_size = 1024";
            pageSize.ExecuteNonQuery();
        }
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE profile (section TEXT NOT NULL, game TEXT NOT NULL, day TEXT NOT NULL,
                value TEXT NOT NULL, PRIMARY KEY (section, game, day)) WITHOUT ROWID;
            CREATE TABLE metadata (name TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID;
            PRAGMA user_version = 1;
            """;
        command.ExecuteNonQuery();
        profile.Write(connection, transaction, json);
        if (lastBackup is DateTime time)
            WriteBackupTime(connection, transaction, time);
        transaction.Commit();
    }

    internal string Read(bool recoverInterruptedWrite = false)
    {
        using var connection = Open(recoverInterruptedWrite ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly);
        using var transaction = connection.BeginTransaction(deferred: true);
        CheckVersion(connection, transaction);
        var rows = ReadRows(connection, transaction);
        if (!rows.Remove(("settings", "", ""), out string? settings))
            throw new InvalidDataException("SQLite-Profil ohne Einstellungen.");

        var root = JsonNode.Parse(settings)!.AsObject();
        var lastPlayed = new JsonObject();
        var playTime = new JsonObject();
        var history = new JsonObject();
        foreach (var ((section, game, day), value) in rows)
        {
            switch (section)
            {
                case "last_played": lastPlayed.Add(game, JsonNode.Parse(value)); break;
                case "play_time": playTime.Add(game, JsonNode.Parse(value)); break;
                case "play_time_by_day":
                    if (history[game] is not JsonObject days)
                        history[game] = days = new JsonObject();
                    days.Add(day, JsonNode.Parse(value));
                    break;
                default: throw new InvalidDataException("Unbekannter SQLite-Profilabschnitt.");
            }
        }

        root["last_played"] = lastPlayed;
        root["play_time"] = playTime;
        root["play_time_by_day"] = history;
        return root.ToJsonString();
    }

    internal void Write(string json)
    {
        using var connection = Open(SqliteOpenMode.ReadWrite);
        using var transaction = connection.BeginTransaction();
        CheckVersion(connection, transaction);
        Write(connection, transaction, json);
        transaction.Commit();
    }

    private void Write(SqliteConnection connection, SqliteTransaction transaction, string json)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        var previous = ReadRows(connection, transaction);
        using var upsert = connection.CreateCommand();
        using var delete = connection.CreateCommand();
        upsert.Transaction = delete.Transaction = transaction;
        upsert.CommandText = "INSERT OR REPLACE INTO profile (section, game, day, value) VALUES ($section, $game, $day, $value)";
        delete.CommandText = "DELETE FROM profile WHERE section = $section AND game = $game AND day = $day";
        foreach (var command in new[] { upsert, delete })
        {
            command.Parameters.Add("$section", SqliteType.Text);
            command.Parameters.Add("$game", SqliteType.Text);
            command.Parameters.Add("$day", SqliteType.Text);
        }
        upsert.Parameters.Add("$value", SqliteType.Text);

        void Sync(string section, string game, string day, string value)
        {
            if (previous.Remove((section, game, day), out string? old) && old == value)
                return;
            SetKey(upsert, section, game, day);
            upsert.Parameters["$value"].Value = value;
            upsert.ExecuteNonQuery();
        }

        foreach (string section in new[] { "last_played", "play_time", "play_time_by_day" })
        {
            if (root[section] is JsonObject games)
            {
                foreach (var (game, value) in games)
                {
                    if (section == "play_time_by_day")
                    {
                        if (value is JsonObject days)
                            foreach (var (day, seconds) in days)
                                Sync(section, game, day, seconds!.ToJsonString());
                    }
                    else if (value != null)
                    {
                        Sync(section, game, "", value.ToJsonString());
                    }
                }
            }
            root.Remove(section);
        }
        Sync("settings", "", "", root.ToJsonString());

        foreach (var (section, game, day) in previous.Keys)
        {
            SetKey(delete, section, game, day);
            delete.ExecuteNonQuery();
        }
    }

    private static void SetKey(SqliteCommand command, string section, string game, string day)
    {
        command.Parameters["$section"].Value = section;
        command.Parameters["$game"].Value = game;
        command.Parameters["$day"].Value = day;
    }

    private static Dictionary<(string, string, string), string> ReadRows(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT section, game, day, value FROM profile";
        using var reader = command.ExecuteReader();
        var result = new Dictionary<(string, string, string), string>();
        while (reader.Read())
            result.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)), reader.GetString(3));
        return result;
    }

    private static void CheckVersion(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version";
        if ((long)command.ExecuteScalar()! != Version)
            throw new InvalidDataException("Nicht unterstützte SQLite-Profilversion.");
    }

    internal DateTime? ReadBackupTime()
    {
        using var connection = Open(SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM metadata WHERE name = 'last_backup'";
        return DateTime.TryParse(command.ExecuteScalar() as string, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var time) ? time : null;
    }

    internal void WriteBackupTime(DateTime time)
    {
        using var connection = Open(SqliteOpenMode.ReadWrite);
        using var transaction = connection.BeginTransaction();
        WriteBackupTime(connection, transaction, time);
        transaction.Commit();
    }

    private static void WriteBackupTime(SqliteConnection connection, SqliteTransaction transaction, DateTime time)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR REPLACE INTO metadata VALUES ('last_backup', $time)";
        command.Parameters.AddWithValue("$time", time.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }
}
