using System.IO;
using System.Windows.Input;
using Soffritto.Core.Configuration;
using Soffritto.Desktop.Infrastructure;

namespace Soffritto.Desktop.ViewModels;

/// <summary>The seed of one backend in the setup's “Docker” tab: whose it is, its file, what it lacks and its actions.</summary>
public sealed class SeedRowViewModel : ObservableObject
{
    private string databaseText = string.Empty;
    private string seedText = string.Empty;
    private string seedToolTip = string.Empty;
    private string missingText = "Reading the migrations…";
    private string missingBadge = string.Empty;
    private string verifyText = string.Empty;

    public SeedRowViewModel(BackendConfiguration backend, ICommand align, ICommand verify)
    {
        Id = backend.Id;
        AlignCommand = align;
        VerifyCommand = verify;
        ShowSeed(backend);
    }

    public string Id { get; }

    /// <summary>Engine and database, e.g. “PostgreSQL · shopdb”.</summary>
    public string DatabaseText { get => databaseText; private set => SetProperty(ref databaseText, value); }

    /// <summary>The seed's file name; its folder is in <see cref="SeedToolTip"/>.</summary>
    public string SeedText { get => seedText; private set => SetProperty(ref seedText, value); }

    public string SeedToolTip { get => seedToolTip; private set => SetProperty(ref seedToolTip, value); }

    public string MissingText { get => missingText; private set => SetProperty(ref missingText, value); }

    public string MissingBadge { get => missingBadge; private set => SetProperty(ref missingBadge, value); }

    /// <summary>The migrations the seed lacks; null when they cannot be read (e.g. a seed never verified).</summary>
    public int? Missing { get; private set; }

    /// <summary>Progress and outcome of “Verify seed”.</summary>
    public string VerifyText
    {
        get => verifyText;
        set
        {
            if (SetProperty(ref verifyText, value))
            {
                OnPropertyChanged(nameof(VerifyVisibility));
            }
        }
    }

    public string VerifyVisibility => verifyText.Length == 0 ? "Collapsed" : "Visible";

    public ICommand AlignCommand { get; }

    public ICommand VerifyCommand { get; }

    public void Show(BackendConfiguration backend, int? missing, string detail)
    {
        ShowSeed(backend);
        Missing = missing;
        MissingText = detail.Length > 0 ? char.ToUpper(detail[0]) + detail[1..] : detail;
        MissingBadge = missing > 0 ? missing.Value.ToString() : string.Empty;
    }

    private void ShowSeed(BackendConfiguration backend)
    {
        var database = backend.Seed!.Database;
        DatabaseText = string.Join(" · ", new[] { database.EngineName, database.DatabaseName }.Where(s => s.Length > 0));
        var path = backend.Seed.Path;
        SeedText = path.Length == 0 ? "No seed file yet" : Path.GetFileName(path);
        SeedToolTip = path.Length == 0 ? "Databases start empty and the migrations build them. “Align seed” creates the first seed." : path;
    }
}
