using Android.Widget;
using Android.Views;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.Android.Views.Settings.CalendarContactsToDo;

/// <summary>
/// To Do preferences: new task list, start view, completed tasks, sound and delete confirmation (Windows
/// ToDoPreferenceSettingsPage, iOS ToDoPreferenceSettingsPageViewController). Each pop-up pair stacks under the card
/// text; the second pop-up shows only when the first choice asks for it.
/// </summary>
public sealed class ToDoPreferenceSettingsPageFragment : SettingsPageFragment<ToDoPreferenceSettingsPageViewModel>
{
    protected override void BuildPage()
    {
        var vm = VM;
        var creationList = Bind.PopUp<ToDoPreferenceSettingsPageViewModel, TaskListPreferenceOption>(vm, s => s.TaskLists.ToList(), o => o.DisplayText,
            nameof(vm.SelectedCreationList), s => s.SelectedCreationList, (s, v) => s.SelectedCreationList = v, itemsCollection: vm.TaskLists);
        var creationCard = StackedCard(Translator.Mobile_ToDo_AddressBookList, null, WinoIconGlyph.None, creationList);
        Bind.Visible(creationCard, vm, nameof(vm.ShouldShowSpecificCreationList), s => s.ShouldShowSpecificCreationList);
        var startList = Bind.PopUp<ToDoPreferenceSettingsPageViewModel, TaskListPreferenceOption>(vm, s => s.TaskLists.ToList(), o => o.DisplayText,
            nameof(vm.SelectedStartList), s => s.SelectedStartList, (s, v) => s.SelectedStartList = v, itemsCollection: vm.TaskLists);
        var startListCard = StackedCard(Translator.Mobile_ToDo_StartList, null, WinoIconGlyph.None, startList);
        Bind.Visible(startListCard, vm, nameof(vm.ShouldShowSpecificStartList), s => s.ShouldShowSpecificStartList);
        var hideDelay = Bind.PopUp<ToDoPreferenceSettingsPageViewModel, CompletedTaskHideDelayOption>(vm, s => s.CompletedTaskHideDelays.ToList(), o => o.DisplayText,
            nameof(vm.SelectedCompletedTaskHideDelay), s => s.SelectedCompletedTaskHideDelay, (s, v) => s.SelectedCompletedTaskHideDelay = v);
        var hideDelayCard = StackedCard(Translator.Mobile_ToDo_HideAfter, null, WinoIconGlyph.None, hideDelay);
        Bind.Visible(hideDelayCard, vm, nameof(vm.ShouldShowHideDelay), s => s.ShouldShowHideDelay);

        AddGroup(null,
            StackedCard(Translator.Mobile_ToDo_NewTasksGoTo, null, WinoIconGlyph.Add,
                Bind.PopUp<ToDoPreferenceSettingsPageViewModel, DestinationBehaviorOption>(vm, s => s.DestinationBehaviors.ToList(), o => o.DisplayText,
                    nameof(vm.SelectedDestinationBehavior), s => s.SelectedDestinationBehavior, (s, v) => s.SelectedDestinationBehavior = v)),
            creationCard,
            StackedCard(Translator.Mobile_ToDo_StartView, null, WinoIconGlyph.Home,
                Bind.PopUp<ToDoPreferenceSettingsPageViewModel, ToDoStartViewOption>(vm, s => s.StartViews.ToList(), o => o.DisplayText,
                    nameof(vm.SelectedStartView), s => s.SelectedStartView, (s, v) => s.SelectedStartView = v)),
            startListCard);

        AddGroup(Translator.Mobile_ToDo_CompletedTasks,
            StackedCard(Translator.Mobile_ToDo_CompletedTasks, null, WinoIconGlyph.Checkmark,
                Bind.PopUp<ToDoPreferenceSettingsPageViewModel, CompletedTaskTreatmentOption>(vm, s => s.CompletedTaskTreatments.ToList(), o => o.DisplayText,
                    nameof(vm.SelectedCompletedTaskTreatment), s => s.SelectedCompletedTaskTreatment, (s, v) => s.SelectedCompletedTaskTreatment = v)),
            hideDelayCard);

        AddGroup(null,
            Card(Translator.Mobile_ToDo_CompletionSound, null, WinoIconGlyph.Speaker,
                Bind.Switch(vm, nameof(vm.IsTaskCompletionSoundEnabled), s => s.IsTaskCompletionSoundEnabled, (s, v) => s.IsTaskCompletionSoundEnabled = v, Translator.Mobile_ToDo_CompletionSound)),
            Card(Translator.Mobile_ToDo_ConfirmDelete, null, WinoIconGlyph.Delete,
                Bind.Switch(vm, nameof(vm.IsTaskDeleteConfirmationEnabled), s => s.IsTaskDeleteConfirmationEnabled, (s, v) => s.IsTaskDeleteConfirmationEnabled = v, Translator.Mobile_ToDo_ConfirmDelete)));
    }
}
