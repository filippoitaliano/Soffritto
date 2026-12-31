using System.Windows.Input;
using Soffritto.Core.Configuration;
using Soffritto.Desktop.Infrastructure;

namespace Soffritto.Desktop.ViewModels;

/// <summary>The seed of one backend in the setup's “Docker” tab: whose it is, its file, what it lacks and its actions.</summary>
public sealed class SeedRowViewModel : ObservableObject
{
    private string title = string.Empty;
    private string seedText = string.Empty;
    private string missingText = "missing migrations: reading…";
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

    /// <summary>Repository, engine and database, e.g. “shop · PostgreSQL · shopdb”.</summary>
    public string Title { get => title; private set => SetProperty(ref title, value); }

    public string SeedText { get => seedText; private set => SetProperty(ref seedText, value); }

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
        MissingText = detail;
        MissingBadge = missing > 0 ? missing.Value.ToString() : string.Empty;
    }

    private void ShowSeed(BackendConfiguration backend)
    {
        var database = backend.Seed!.Database;
        Title = string.Join(" · ", new[] { backend.Id, database.EngineName, database.DatabaseName }.Where(s => s.Length > 0));
        SeedText = backend.Seed.Path.Length == 0 ? "No seed file: databases start empty and the migrations build them" : backend.Seed.Path;
    }
}
