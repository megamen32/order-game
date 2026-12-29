using UnityEngine;
using Unity.Mathematics;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private enum PushLockState { Pending, Ready, Unreachable }
        private bool pushLockActive;
        private int pushLockSide, pushLockSlot;
        private Card pushLockCard;
        private PushLockState pushLockState;
        private string pushPlanningNotice = "";
        private RoundTrace pushPlanningTrace;
        private Lane[] pushPlanningRows;

        // Planning-only state. It is never stored in Card, archives or wire rows.
        // Match a unique immutable card within its stable side/slot, not the
        // selected index: inserting/reordering earlier cards must not retarget a lock.
        private bool FindLockedPush(out int targetLane, out int index)
        {
            targetLane = index = -1;
            if (!pushLockActive) return false;
            for (int l = 0; l < cards.Count; l++)
            {
                if (laneSides[l] != pushLockSide || laneSlots[l] != pushLockSlot || !sideLanes[pushLockSide].Contains(l)) continue;
                for (int i = 0; i < cards[l].Count; i++)
                {
                    if (!cards[l][i].Equals(pushLockCard)) continue;
                    if (index >= 0) return false;
                    targetLane = l; index = i;
                }
            }
            return index >= 0;
        }

        private bool SelectedPushLocked => SelectedCard && FindLockedPush(out int target, out int index)
            && lane == target && selected == index;
        private bool PushManualSubmissionAllowed => !pushLockActive || (pushLockState == PushLockState.Ready && CurrentPushTrace(out _));
        private string CurrentPushPlanningNotice => pushLockActive ? pushLockState switch
        {
            PushLockState.Pending => "Привязка: расчёт",
            PushLockState.Unreachable => "Не удалось подобрать вектор при этой силе",
            _ => "Привязка к цели включена"
        } : pushPlanningNotice;

        private void ClearPushPlanningLock(string notice = "")
        {
            pushLockActive = false;
            pushPlanningNotice = notice;
        }

        private void ReleasePushPlanningForSubmission()
        {
            if (pushLockActive) ClearPushPlanningLock(PushManualSubmissionAllowed ? "" : "Время вышло: сохранён последний вектор");
        }

        private void BindPushPlanningTrace()
        {
            pushPlanningTrace = shadow;
            pushPlanningRows = EditHistory.Copy(Lanes());
        }

        private bool CurrentPushTrace(out Lane[] rows)
        {
            rows = Lanes();
            return shadow != null && shadow.Complete && ReferenceEquals(pushPlanningTrace, shadow) &&
                pushPlanningRows != null && SameLanes(pushPlanningRows, rows);
        }

        private void DirtyPushPlanning()
        {
            if (loadingPreset || restoringHistory) { ClearPushPlanningLock(); return; }
            if (!pushLockActive) return;
            if (!FindLockedPush(out int target, out _) || !CanEditLane(target))
            {
                ClearPushPlanningLock("Привязка снята: карта перемещена, удалена или неоднозначна");
                return;
            }
            pushLockState = PushLockState.Pending;
        }

        // If strength changes while locked the card identity remains the same.
        private void TrackLockedPushEdit(Card replacement)
        {
            if (SelectedPushLocked && replacement.Kind == CardKind.Push) pushLockCard = replacement;
            else if (replacement.Kind == CardKind.Push && !pushLockActive) pushPlanningNotice = "";
        }

        private bool ResolveSelectedPush(out Card replacement)
        {
            replacement = default;
            if (!SelectedCard || cards[lane][selected].Kind != CardKind.Push || !CurrentPushTrace(out var rows)) return false;
            var context = SelectedContext();
            return ArenaSimulation.TryResolvePlannedPush(shadow, StartSnapshot(), rows, context.Side, laneSlots[lane], selected, out replacement);
        }

        private void AimSelectedPush()
        {
            if (!SelectedCard || SelectedPushLocked) return;
            if (activeText >= 0) CloseActiveParameterText();
            if (!ResolveSelectedPush(out var replacement))
            {
                pushPlanningNotice = shadow != null && !shadow.Complete ? "Подождите расчёта" : "Не удалось подобрать вектор при этой силе";
                return;
            }
            pushPlanningNotice = "";
            CommitParameterCard(replacement, CaptureParameterTick());
            ResetParameterEditor();
        }

        private void ToggleSelectedPushLock()
        {
            if (!SelectedCard || cards[lane][selected].Kind != CardKind.Push) return;
            if (SelectedPushLocked)
            {
                ClearPushPlanningLock("Привязка снята");
                ResetParameterEditor();
                return;
            }
            if (pushLockActive)
            {
                pushPlanningNotice = "Сначала снимите другую привязку";
                return;
            }
            if (activeText >= 0) CloseActiveParameterText();
            var card = cards[lane][selected];
            // Existing aimed cards stay legacy until an explicit, successful
            // conversion; a failed action never changes the saved intent.
            if (card.Black == Modifier.AimAtVial)
            {
                if (!ResolveSelectedPush(out var replacement)) { pushPlanningNotice = "Не удалось подобрать вектор при этой силе"; return; }
                CommitParameterCard(replacement, CaptureParameterTick());
                card = replacement;
            }
            pushLockSide = laneSides[lane]; pushLockSlot = laneSlots[lane];
            pushLockCard = card; pushLockActive = true; pushLockState = PushLockState.Pending;
            if (!FindLockedPush(out _, out _)) ClearPushPlanningLock("Одинаковые карты: привязка неоднозначна");
            ResetParameterEditor();
        }

        private void UpdateLockedPush()
        {
            if (!pushLockActive || pushLockState != PushLockState.Pending || shadow == null ||
                !shadow.Complete || cast != null || gizmoDragging || scalarDragging || activeText >= 0 || DraggingCard) return;
            if (!FindLockedPush(out int target, out int index) || !CanEditLane(target))
            {
                ClearPushPlanningLock("Привязка снята: карта недоступна");
                return;
            }
            if (!CurrentPushTrace(out var rows) || !ArenaSimulation.TryResolvePlannedPush(shadow, StartSnapshot(), rows, pushLockSide == 0 ? -1 : 1, pushLockSlot, index, out Card replacement))
            {
                pushLockState = PushLockState.Unreachable;
                return;
            }
            if (replacement.Equals(cards[target][index]))
            {
                pushLockState = PushLockState.Ready;
                return;
            }
            cards[target][index] = replacement;
            pushLockCard = replacement;
            ResetParameterEditor();
            Refresh(); // derive a fresh trace, then verify the explicit vector
        }

        internal bool VerifyPushPlanning(Camera camera)
        {
            // Editor-only synthetic table; never use a player's actual save.
            if (Application.isPlaying) return false;
            if (orbitCamera == null) PrepareArenaCamera(camera);
            var before = EditHistory.Copy(Lanes());
            bool ready = presetReady;
            bool detailed = detailedInterface;
            presetReady = false;
            try
            {
                ApplySavedRows(new[] { new Lane(-1, 0, new[] { new Card(CardKind.CreateSphere),
                    new Card(CardKind.Push, strength: .8f).WithDirection(new float3(0, 0, 1)),
                    new Card(CardKind.Push) }),
                    new Lane(1, 0, System.Array.Empty<Card>()) });
                SelectLane(sideLanes[0][0]); selected = 2; detailedInterface = false; Refresh(); ResetParameterEditor();
                var initial = cards[lane][selected];
                AimSelectedPush();
                if (!cards[lane][selected].Equals(initial) || string.IsNullOrEmpty(CurrentPushPlanningNotice)) return false;
                CommitParameterCard(initial.WithAim(initial.AimOffset, 1.8f), 0);
                AimSelectedPush();
                var directed = cards[lane][selected];
                if (!directed.HasDirection || directed.Black == Modifier.AimAtVial || directed.Strength != 1.8f) return false;
                ToggleSelectedPushLock(); UpdateLockedPush();
                if (!SelectedPushLocked || !PushManualSubmissionAllowed) return false;
                editorLane = lane; editorIndex = selected; parameterText[0] = ParameterFormat(directed.Direction.x + .1f);
                CommitParameterText(0);
                if (!cards[lane][selected].Equals(directed)) return false;
                DrawParameterGizmo();
                if (gizmo == null || gizmo[0].activeSelf) return false;
                // Move the planned creator while preserving the separately stored lock.
                selected = 0;
                var creator = cards[lane][selected];
                CommitParameterCard(creator.WithAim(new float3(0, 0, .2f), creator.Strength), 0);
                selected = 2;
                if (!SelectedPushLocked || PushManualSubmissionAllowed) return false;
                UpdateLockedPush(); UpdateLockedPush();
                var adjusted = cards[lane][selected];
                if (!PushManualSubmissionAllowed || !SelectedPushLocked || adjusted.Equals(directed) || adjusted.Strength != directed.Strength) return false;
                ToggleSelectedPushLock();
                if (SelectedPushLocked || !cards[lane][selected].Equals(adjusted)) return false;
                DrawParameterGizmo();
                if (!gizmo[0].activeSelf) return false;
                // Lower strength under a lock; manual submission must stop, while
                // authoritative timeout may retain only the last actual vector.
                ToggleSelectedPushLock(); UpdateLockedPush();
                CommitParameterCard(adjusted.WithAim(adjusted.AimOffset, 0f), 0);
                var insufficient = cards[lane][selected]; UpdateLockedPush();
                if (PushManualSubmissionAllowed || !cards[lane][selected].Equals(insufficient)) return false;
                ReleasePushPlanningForSubmission();
                return PushManualSubmissionAllowed && !SelectedPushLocked && cards[lane][selected].Equals(insufficient) &&
                    CurrentPushPlanningNotice.Contains("последний вектор");
            }
            finally
            {
                ClearPushPlanningLock(); detailedInterface = detailed;
                ApplySavedRows(before); Refresh(); ResetParameterEditor(); presetReady = ready;
            }
        }
    }
}
