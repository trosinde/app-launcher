using System.Collections.ObjectModel;
using System.IO;
using AppStart.Core.Configuration;
using AppStart.Core.Learning;
using AppStart.Setup.Engine;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AppStart.Setup.ViewModels;

/// <summary>One allowed helper program in the inline list "Helper programs" of wizard step 1.</summary>
public sealed partial class HelperItem(AllowedChild entry, string state, bool stateOk) : ObservableObject
{
    public AllowedChild Entry { get; } = entry;

    public string FileName => Path.GetFileName(Entry.Exe);

    public string Exe => Entry.Exe;

    public string CheckText => SetupTexts.CheckText(Entry.Check);

    public string State { get; } = state;

    public bool StateOk { get; } = stateOk;

    public bool IsUnsigned => Entry.Check == IntegrityCheck.Sha256;

    [ObservableProperty]
    private bool _isChecked;
}

/// <summary>
/// The inline list "Helper programs" under "Protection for &lt;application&gt;" (docs/ui-designs/Main, change
/// simplify-helper-programs-ui, spec installation "Other programs in the wizard"): Add EXE…, Learn…, Remove,
/// Update checksum. Every change goes straight to the application row; the mode follows the list (design D1).
/// </summary>
public sealed partial class HelperListViewModel : ObservableObject
{
    private readonly ISetupEngine _engine;
    private readonly IUiServices _ui;
    private readonly AppItemViewModel _app;
    private readonly Func<AppItemViewModel, Task<string?>> _saveApp;

    /// <param name="saveApp">Saves the application before learning mode starts (design D2); returns an error text or null.</param>
    public HelperListViewModel(ISetupEngine engine, IUiServices ui, AppItemViewModel app, Func<AppItemViewModel, Task<string?>> saveApp)
    {
        _engine = engine;
        _ui = ui;
        _app = app;
        _saveApp = saveApp;
        foreach (var child in app.AllowedChildren)
        {
            Items.Add(ToItem(child));
        }

        Items.CollectionChanged += (_, _) =>
        {
            _app.AllowedChildren = [.. Items.Select(i => i.Entry)];
            OnPropertyChanged(nameof(UnsignedWarning));
            OnPropertyChanged(nameof(HasItems));
        };
    }

    public ObservableCollection<HelperItem> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    /// <summary>Yellow box under the list: the first unsigned helper (design).</summary>
    public string? UnsignedWarning => Items.FirstOrDefault(i => i.IsUnsigned) is { } u ? SetupTexts.Format(SetupTexts.HelpersUnsignedFormat, u.FileName) : null;

    /// <summary>Errors of the last action, shown inline under the list.</summary>
    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>Note after "Learn…" saved the application (design D2 risk: "Cancel" keeps it).</summary>
    [ObservableProperty]
    private string? _savedNote;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddExeCommand), nameof(LearnCommand), nameof(RemoveCommand), nameof(RehashCommand))]
    private bool _isBusy;

    private bool CanEdit => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddExe()
    {
        ErrorMessage = null;
        var errors = new List<string>();
        foreach (var file in _ui.PickExeFiles())
        {
            try
            {
                var isShell = ChildProcessRules.IsShellOrScriptHost(file);
                if (isShell && !_ui.Confirm(SetupTexts.Format(SetupTexts.ConfirmShellHeadingFormat, Path.GetFileName(file)), SetupTexts.ConfirmShellText))
                {
                    continue;
                }

                if (_engine.WriteViolations(file).Count > 0)
                {
                    errors.Add(SetupTexts.Format(SetupTexts.HelperWritableFormat, Path.GetFileName(file)));
                    continue;
                }

                Upsert(_engine.InspectChild(file, isShell));
            }
            catch (Exception ex)
            {
                errors.Add(SetupTexts.Format(SetupTexts.InspectFailedFormat, Path.GetFileName(file), ex.Message));
            }
        }

        ErrorMessage = errors.Count > 0 ? string.Join(Environment.NewLine, errors) : null;
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Remove()
    {
        foreach (var item in Items.Where(i => i.IsChecked).ToList())
        {
            Items.Remove(item);
        }
    }

    /// <summary>"Update checksum" for the checked SHA-256 entries (all SHA-256 entries when none is checked).</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Rehash()
    {
        ErrorMessage = null;
        var targets = Items.Where(i => i.IsChecked).ToList();
        if (targets.Count == 0)
        {
            targets = [.. Items];
        }

        foreach (var item in targets.Where(i => i.IsUnsigned))
        {
            try
            {
                Upsert(_engine.RehashChild(item.Entry));
            }
            catch (Exception ex)
            {
                ErrorMessage = SetupTexts.Format(SetupTexts.InspectFailedFormat, item.FileName, ex.Message);
            }
        }
    }

    /// <summary>
    /// "Learn…" (design D2): saves the application first, then the learn dialog and the suggestions dialog; applied
    /// programs land in this list. When saving fails, learning mode does not start and the error is shown here.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task LearnAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        try
        {
            if (await _saveApp(_app) is { } saveError)
            {
                ErrorMessage = saveError;
                return;
            }

            SavedNote = SetupTexts.Format(SetupTexts.LearnSavedFormat, _app.Name);
        }
        finally
        {
            IsBusy = false;
        }

        var learn = new LearnViewModel(_engine, _app.Id, _app.Name, TimeProvider.System);
        if (!learn.Start())
        {
            ErrorMessage = learn.ErrorMessage;
            return;
        }

        _ui.ShowLearn(learn);
        if (learn.Outcome != LearnOutcome.Finished)
        {
            return;
        }

        LearnRecording? recording;
        try
        {
            recording = _engine.GetRecording(_app.Id);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            return;
        }

        var result = new LearnResultViewModel(_engine, _app.Id, _app.Name, recording);
        if (_ui.ShowLearnResult(result) && result.Selected is { } selected)
        {
            foreach (var child in selected)
            {
                Upsert(child);
            }
        }
    }

    private void Upsert(AllowedChild entry)
    {
        var existing = Items.FirstOrDefault(i => ChildPrograms.SamePath(i.Exe, entry.Exe));
        var item = ToItem(entry);
        if (existing is null)
        {
            Items.Add(item);
        }
        else
        {
            Items[Items.IndexOf(existing)] = item;
        }
    }

    private HelperItem ToItem(AllowedChild entry)
    {
        try
        {
            var check = _engine.VerifyChild(entry);
            if (check.Success)
            {
                return new HelperItem(entry, entry.Check == IntegrityCheck.Sha256 ? SetupTexts.HelperStateNotSigned : SetupTexts.HelperStateOk, true);
            }

            return check.Detail == string.Format(SetupEngineTexts.ChildMissing, entry.Exe)
                ? new HelperItem(entry, SetupTexts.HelperStateMissing, false)
                : new HelperItem(entry, entry.Check == IntegrityCheck.Sha256 ? SetupTexts.HelperStateRenew : SetupTexts.HelperStateInvalid, false);
        }
        catch (Exception)
        {
            return new HelperItem(entry, SetupTexts.HelperStateInvalid, false);
        }
    }
}
