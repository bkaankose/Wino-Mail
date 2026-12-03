using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Tasks;
using Wino.Core.Requests;
using Wino.Core.Domain.Helpers;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// One row in the task list, and the subject of the detail drawer.
/// <para>
/// <see cref="AccountTask"/> is a plain SQLite entity with no change notification, so before this
/// wrapper existed every star or checkbox had to reload the whole surface to repaint. Toggles write
/// through to the entity and raise notifications locally; the owning view model persists in the
/// background and reverts this object if the write fails.
/// </para>
/// </summary>
public partial class TaskItemViewModel : ObservableObject
{
    private AccountTask _originalTask;

    public AccountTask Task { get; private set; }

    public ObservableCollection<TaskStepViewModel> Steps { get; } = [];

    public TaskItemViewModel(AccountTask task, string listName)
    {
        Task = task;
        _originalTask = RequestEntityCloner.Task(task);
        ListName = listName ?? string.Empty;

        foreach (var step in task.Steps ?? [])
            Steps.Add(new TaskStepViewModel(step));

        Steps.CollectionChanged += (_, _) => RefreshStepSummary();
    }

    public AccountTask CreateOriginalSnapshot() => RequestEntityCloner.Task(_originalTask);

    public void SetManualOrder(int order)
    {
        Task.ManualOrder = order;
        _originalTask.ManualOrder = order;
    }

    /// <summary>Applies a request snapshot without requiring the page to mutate item state.</summary>
    public void ApplySnapshot(AccountTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        Task = task;
        _originalTask = RequestEntityCloner.Task(task);
        Steps.Clear();

        foreach (var step in task.Steps ?? [])
            Steps.Add(new TaskStepViewModel(step));

        OnPropertyChanged(nameof(Task));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsImportant));
        OnPropertyChanged(nameof(DueDate));
        OnPropertyChanged(nameof(MyDayDateUtc));
        OnPropertyChanged(nameof(IsInMyDay));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CompletionActionText));
        OnPropertyChanged(nameof(MyDayActionText));
        OnPropertyChanged(nameof(ImportanceActionText));
        OnPropertyChanged(nameof(CompletionAutomationName));
        OnPropertyChanged(nameof(ImportanceAutomationName));
        OnPropertyChanged(nameof(HasNote));
        RefreshExtendedFields();
        RefreshDueDisplay();
        RefreshStepSummary();
    }

    /// <summary>
    /// Applies a step snapshot (created or updated) to the step rows and to the task entity's own step list, so a later
    /// task snapshot (a due date or title change) carries the step's current state instead of reverting it.
    /// </summary>
    public void ApplyStepSnapshot(AccountTaskStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        var existing = Steps.FirstOrDefault(item => item.Step.Id == step.Id);
        if (existing is null)
            Steps.Add(new TaskStepViewModel(step));
        else
            existing.ApplySnapshot(step);

        Task.Steps = ReplaceStep(Task.Steps, step);
        _originalTask.Steps = ReplaceStep(_originalTask.Steps, RequestEntityCloner.TaskStep(step));
        RefreshStepSummary();
    }

    /// <summary>Removes a step from the step rows and from the task entity's own step list.</summary>
    public void RemoveStep(Guid stepId)
    {
        var existing = Steps.FirstOrDefault(item => item.Step.Id == stepId);
        if (existing is not null)
            Steps.Remove(existing);

        Task.Steps = (Task.Steps ?? []).Where(item => item.Id != stepId).ToList();
        _originalTask.Steps = (_originalTask.Steps ?? []).Where(item => item.Id != stepId).ToList();
        RefreshStepSummary();
    }

    private static List<AccountTaskStep> ReplaceStep(List<AccountTaskStep> steps, AccountTaskStep step)
    {
        var result = steps?.ToList() ?? [];
        int index = result.FindIndex(item => item.Id == step.Id);
        if (index >= 0)
            result[index] = step;
        else
            result.Add(step);
        return result;
    }

    public Guid Id => Task.Id;

    [ObservableProperty]
    public partial string ListName { get; set; }

    public string Title
    {
        get => Task.Title;
        set
        {
            if (Task.Title == value) return;

            Task.Title = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CompletionAutomationName));
            OnPropertyChanged(nameof(ImportanceAutomationName));
        }
    }

    public string Notes
    {
        get => Task.Notes;
        set
        {
            if (Task.Notes == value) return;

            Task.Notes = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasNote));
        }
    }

    public bool IsCompleted
    {
        get => Task.IsCompleted;
        set
        {
            if (Task.IsCompleted == value) return;

            Task.IsCompleted = value;
            Task.CompletedAtUtc = value ? DateTime.UtcNow : null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsActive));
            OnPropertyChanged(nameof(CompletionActionText));
            RefreshDueDisplay();
        }
    }

    public bool IsImportant
    {
        get => Task.IsImportant;
        set
        {
            if (Task.IsImportant == value) return;

            Task.IsImportant = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ImportanceActionText));
            OnPropertyChanged(nameof(ImportanceAutomationName));
            RefreshExtendedFields();
        }
    }

    public DateTime? DueDate
    {
        get => Task.DueDate;
        set
        {
            var normalized = value?.Date;
            if (Task.DueDate == normalized) return;

            Task.DueDate = normalized;
            OnPropertyChanged();
            RefreshDueDisplay();
        }
    }

    /// <summary>
    /// The day this task was pulled into My Day. Membership is "this is today", so no timer or
    /// background job is needed to empty the list overnight.
    /// </summary>
    public DateTime? MyDayDateUtc
    {
        get => Task.MyDayDateUtc;
        set
        {
            var normalized = value?.Date;
            if (Task.MyDayDateUtc == normalized) return;

            Task.MyDayDateUtc = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsInMyDay));
            OnPropertyChanged(nameof(MyDayActionText));
            RefreshDetailSummary();
        }
    }

    public bool IsInMyDay => MyDayCalendar.IsToday(Task.MyDayDateUtc);
    public bool IsActive => !Task.IsCompleted;
    public bool IsReadOnly => Task.IsReadOnly;
    public bool IsEditable => !Task.IsReadOnly;

    public string MyDayActionText => IsInMyDay ? Translator.ToDoPage_RemoveFromMyDay : Translator.ToDoPage_AddToMyDay;
    public string ImportanceActionText => IsImportant ? Translator.ToDoPage_RemoveImportance : Translator.ToDoPage_MarkImportant;
    public string CompletionActionText => IsCompleted ? Translator.ToDoPage_MarkNotCompleted : Translator.ToDoPage_MarkCompleted;

    /// <summary>Names the row's completion check box and importance button after the task, for screen readers.</summary>
    public string CompletionAutomationName => string.Format(Translator.ToDoPage_MarkTaskCompleted, Title);
    public string ImportanceAutomationName => string.Format(IsImportant ? Translator.ToDoPage_RemoveTaskImportance : Translator.ToDoPage_MarkTaskImportant, Title);

    public bool HasNote => !string.IsNullOrWhiteSpace(Task.Notes);
    public bool HasDueDate => Task.DueDate.HasValue;
    public bool HasSteps => Steps.Count > 0;

    /// <summary>Relative due text: "Due today", "Due Friday", "3 days overdue". A completed task is never overdue.</summary>
    public string DueDisplayText
    {
        get
        {
            if (Task.DueDate is not { } due)
                return string.Empty;

            var days = (due.Date - DateTime.Now.Date).Days;
            return days switch
            {
                < -1 when Task.IsCompleted => string.Format(Translator.ToDoPage_DueOn, due.ToString(due.Year == DateTime.Now.Year ? DateTimeDisplayFormatter.GetMonthDayPattern(CultureInfo.CurrentCulture, abbreviatedMonth: true) : DateTimeDisplayFormatter.GetDatePattern(CultureInfo.CurrentCulture, abbreviatedMonth: true), CultureInfo.CurrentCulture)),
                < -1 => string.Format(Translator.ToDoPage_DueOverdue, Math.Abs(days)),
                -1 => Translator.ToDoPage_DueYesterday,
                0 => Translator.ToDoPage_DueToday,
                1 => Translator.ToDoPage_DueTomorrow,
                < 7 => string.Format(Translator.ToDoPage_DueOn, due.ToString("dddd", CultureInfo.CurrentCulture)),
                _ => string.Format(Translator.ToDoPage_DueOn, due.ToString(DateTimeDisplayFormatter.GetMonthDayPattern(CultureInfo.CurrentCulture, abbreviatedMonth: true), CultureInfo.CurrentCulture))
            };
        }
    }

    /// <summary>Overdue only matters while the task is still open.</summary>
    public bool IsOverdue => !Task.IsCompleted && Task.DueDate is { } due && due.Date < DateTime.Now.Date;

    /// <summary>The screen-reader name of the task row: title, then completion, importance and due state.</summary>
    public string AutomationName
    {
        get
        {
            var parts = new List<string>(4) { Title ?? string.Empty };
            if (IsCompleted) parts.Add(Translator.ToDoPage_Completed);
            if (IsImportant) parts.Add(Translator.ToDoPage_Important);
            if (HasDueDate) parts.Add(DueDisplayText);
            return string.Join(", ", parts.Where(part => !string.IsNullOrEmpty(part)));
        }
    }

    public override string ToString() => AutomationName;

    public string StepSummaryText
        => Steps.Count == 0
            ? string.Empty
            : string.Format(Translator.ToDoPage_StepSummary, CompletedStepCount, StepCount);

    public int StepCount => Steps.Count;
    public int CompletedStepCount => Steps.Count(step => step.IsCompleted);

    /// <summary>
    /// Status segments for the drawer's pinned header. They repeat what the schedule section holds
    /// so the task's due state stays readable while a long step list scrolls.
    /// </summary>
    public bool HasDetailSummary => HasDueDate || IsInMyDay || ShowSummaryListName;

    public bool ShowSummaryListName => ShowListName && !string.IsNullOrEmpty(ListName);
    public bool ShowMyDaySummarySeparator => HasDueDate && IsInMyDay;
    public bool ShowListSummarySeparator => (HasDueDate || IsInMyDay) && ShowSummaryListName;

    public string CreatedOnText
        => string.Format(Translator.ToDoPage_CreatedOn, Task.CreatedAtUtc.ToLocalTime().ToString(DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(CultureInfo.CurrentCulture, abbreviatedWeekday: true), CultureInfo.CurrentCulture));

    /// <summary>Metadata line label for the owning list. Hidden when the surface is a single list.</summary>
    [ObservableProperty]
    public partial bool ShowListName { get; set; }

    public DateTime? ReminderAtUtc => Task.ReminderAtUtc;
    public bool HasReminder => Task.ReminderAtUtc.HasValue;

    /// <summary>"Remind me at 9:00 AM, Tue, Nov 24", or "Remind me" without a reminder.</summary>
    public string ReminderDisplayText
    {
        get
        {
            if (Task.ReminderAtUtc is not { } reminderUtc)
                return Translator.ToDoPage_RemindMe;

            var culture = CultureInfo.CurrentCulture;
            var local = DateTime.SpecifyKind(reminderUtc, DateTimeKind.Utc).ToLocalTime();
            var time = DateTimeDisplayFormatter.FormatTime(local, DateTimeDisplayFormatter.GetDefaultTimeDisplayType(culture), culture);
            var day = local.Date == DateTime.Now.Date
                ? Translator.ToDoPage_DuePresetToday
                : local.ToString(DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(culture, abbreviatedWeekday: true, abbreviatedMonth: true), culture);

            return string.Format(Translator.ToDoPage_ReminderAt, $"{time}, {day}");
        }
    }

    public TaskPriority Priority => TaskFields.GetEffectivePriority(Task);
    public bool HasPriority => Priority is TaskPriority.High or TaskPriority.Low;

    public string PriorityDisplayText => Priority switch
    {
        TaskPriority.High => Translator.ToDoPage_PriorityHigh,
        TaskPriority.Low => Translator.ToDoPage_PriorityLow,
        TaskPriority.Normal => Translator.ToDoPage_PriorityNormal,
        _ => Translator.ToDoPage_Priority
    };

    public List<string> CategoryNames => TaskFields.GetCategories(Task).ToList();
    public bool HasCategories => !string.IsNullOrWhiteSpace(Task.Categories);
    public string CategorySummaryText => string.Join(", ", TaskFields.GetCategories(Task));

    public string Recurrence => TaskFields.NormalizeRecurrence(Task.Recurrence);
    public bool IsRecurring => Recurrence is not null;

    /// <summary>"Every weekday", or "Repeat" without a rule.</summary>
    public string RecurrenceDisplayText => TaskRecurrenceRule.Describe(Task.Recurrence);

    public void RefreshExtendedFields()
    {
        OnPropertyChanged(nameof(ReminderAtUtc));
        OnPropertyChanged(nameof(HasReminder));
        OnPropertyChanged(nameof(ReminderDisplayText));
        OnPropertyChanged(nameof(Priority));
        OnPropertyChanged(nameof(HasPriority));
        OnPropertyChanged(nameof(PriorityDisplayText));
        OnPropertyChanged(nameof(CategoryNames));
        OnPropertyChanged(nameof(HasCategories));
        OnPropertyChanged(nameof(CategorySummaryText));
        OnPropertyChanged(nameof(Recurrence));
        OnPropertyChanged(nameof(IsRecurring));
        OnPropertyChanged(nameof(RecurrenceDisplayText));
    }

    public void RefreshStepSummary()
    {
        OnPropertyChanged(nameof(StepSummaryText));
        OnPropertyChanged(nameof(HasSteps));
        OnPropertyChanged(nameof(StepCount));
        OnPropertyChanged(nameof(CompletedStepCount));
    }

    public void RefreshDueDisplay()
    {
        OnPropertyChanged(nameof(DueDisplayText));
        OnPropertyChanged(nameof(HasDueDate));
        OnPropertyChanged(nameof(IsOverdue));
        RefreshDetailSummary();
    }

    private void RefreshDetailSummary()
    {
        OnPropertyChanged(nameof(HasDetailSummary));
        OnPropertyChanged(nameof(ShowSummaryListName));
        OnPropertyChanged(nameof(ShowMyDaySummarySeparator));
        OnPropertyChanged(nameof(ShowListSummarySeparator));
    }

    partial void OnListNameChanged(string value) => RefreshDetailSummary();

    partial void OnShowListNameChanged(bool value) => RefreshDetailSummary();
}
