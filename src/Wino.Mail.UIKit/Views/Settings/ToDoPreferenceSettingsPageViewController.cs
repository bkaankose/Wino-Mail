using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// To Do preferences (design/pages.js "todo-prefs"): where new tasks go and the start view, how completed tasks are kept,
/// and the completion sound and delete confirmation. Each second choice shows only when the first asks for it.
/// </summary>
public sealed class ToDoPreferenceSettingsPageViewController(ToDoPreferenceSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<ToDoPreferenceSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var creationList = Bind.ChoiceRow<ToDoPreferenceSettingsPageViewModel, TaskListPreferenceOption>(vm, Translator.Mobile_ToDo_AddressBookList,
            s => s.TaskLists.ToList(), option => option.DisplayText,
            nameof(vm.SelectedCreationList), s => s.SelectedCreationList, (s, v) => s.SelectedCreationList = v, itemsProperty: nameof(vm.TaskLists));
        Bind.Visible(creationList, vm, nameof(vm.ShouldShowSpecificCreationList), s => s.ShouldShowSpecificCreationList);
        var startList = Bind.ChoiceRow<ToDoPreferenceSettingsPageViewModel, TaskListPreferenceOption>(vm, Translator.Mobile_ToDo_StartList,
            s => s.TaskLists.ToList(), option => option.DisplayText,
            nameof(vm.SelectedStartList), s => s.SelectedStartList, (s, v) => s.SelectedStartList = v, itemsProperty: nameof(vm.TaskLists));
        Bind.Visible(startList, vm, nameof(vm.ShouldShowSpecificStartList), s => s.ShouldShowSpecificStartList);
        AddSection(null, null,
            Bind.ChoiceRow<ToDoPreferenceSettingsPageViewModel, DestinationBehaviorOption>(vm, Translator.Mobile_ToDo_NewTasksGoTo,
                s => s.DestinationBehaviors.ToList(), option => option.DisplayText,
                nameof(vm.SelectedDestinationBehavior), s => s.SelectedDestinationBehavior, (s, v) => s.SelectedDestinationBehavior = v),
            creationList,
            Bind.ChoiceRow<ToDoPreferenceSettingsPageViewModel, ToDoStartViewOption>(vm, Translator.Mobile_ToDo_StartView,
                s => s.StartViews.ToList(), option => option.DisplayText,
                nameof(vm.SelectedStartView), s => s.SelectedStartView, (s, v) => s.SelectedStartView = v),
            startList);

        var hideDelay = Bind.ChoiceRow<ToDoPreferenceSettingsPageViewModel, CompletedTaskHideDelayOption>(vm, Translator.Mobile_ToDo_HideAfter,
            s => s.CompletedTaskHideDelays.ToList(), option => option.DisplayText,
            nameof(vm.SelectedCompletedTaskHideDelay), s => s.SelectedCompletedTaskHideDelay, (s, v) => s.SelectedCompletedTaskHideDelay = v,
            itemsProperty: nameof(vm.CompletedTaskHideDelays));
        Bind.Visible(hideDelay, vm, nameof(vm.ShouldShowHideDelay), s => s.ShouldShowHideDelay);
        AddSection(Translator.Mobile_ToDo_CompletedTasks, null,
            Bind.ChoiceRow<ToDoPreferenceSettingsPageViewModel, CompletedTaskTreatmentOption>(vm, Translator.Mobile_ToDo_CompletedTasks,
                s => s.CompletedTaskTreatments.ToList(), option => option.DisplayText,
                nameof(vm.SelectedCompletedTaskTreatment), s => s.SelectedCompletedTaskTreatment, (s, v) => s.SelectedCompletedTaskTreatment = v),
            hideDelay);

        AddSection(null, null,
            Bind.SwitchRow(vm, Translator.Mobile_ToDo_CompletionSound, nameof(vm.IsTaskCompletionSoundEnabled),
                s => s.IsTaskCompletionSoundEnabled, (s, v) => s.IsTaskCompletionSoundEnabled = v),
            Bind.SwitchRow(vm, Translator.Mobile_ToDo_ConfirmDelete, nameof(vm.IsTaskDeleteConfirmationEnabled),
                s => s.IsTaskDeleteConfirmationEnabled, (s, v) => s.IsTaskDeleteConfirmationEnabled = v));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);
}
