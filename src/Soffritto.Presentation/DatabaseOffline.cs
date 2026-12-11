namespace Soffritto.Presentation;

/// <summary>Why the database is not queried, and how the panels must present it.</summary>
public enum DatabaseOfflineKind
{
    /// <summary>It will answer soon (starting, stopping, state not read yet): a calm wait with the dot pulsing, no warning text.</summary>
    Waiting,

    /// <summary>Off on purpose, or Docker itself not running: a plain state, not an error.</summary>
    Stopped,

    /// <summary>It should answer and does not (container down): an error, in the card's error FlashCard.</summary>
    Failed,
}

/// <summary>The reason the migrations are not read (for example “Database starting”) and its kind.</summary>
public sealed record DatabaseOfflineState(string Reason, DatabaseOfflineKind Kind);
