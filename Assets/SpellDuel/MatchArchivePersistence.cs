using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private readonly List<MatchArchive.Step> matchArchiveHistory=new();
        private string matchArchiveMode;
        private int matchArchiveSeed,matchArchiveBytes;
        private bool matchArchiveFault,matchArchiveFinal;
        private const string CompletedLocalArchiveKey="Order.CompletedLocalCustomArchive.v1";
        // Keep comfortably below the WebGL PlayerPrefs storage limit.
        private const int CompletedLocalArchiveMaxBytes=384*1024;
        private MatchArchive.Imported importedMatch;
        private Vector2 matchArchiveScroll;
        // Imported local archive view state only. It never writes the board,
        // replays a scenario, creates a backup, or edits the imported document.
        private int archivePreviewIndex=-1;
        private string[] archivePreviewLines=Array.Empty<string>();
        private Vector2 archivePreviewScroll;
        private bool HasLocalArchivePreview => importedMatch!=null&&
            (importedMatch.File.mode=="local"||importedMatch.File.mode=="ai");
        private string matchArchivePath="";
        private bool archiveBackupDone;
        private string archiveMessage="";
        private float archiveMessageUntil;
        private string ArchiveMode => onlineMode?"online":aiMode?"ai":"local";

        private void BeginMatchArchive()
        {
            matchArchiveHistory.Clear();
            matchArchiveBytes=0;
            matchArchiveFault=matchArchiveFinal=false;
            matchArchiveMode=ArchiveMode;
            if(!onlineMode) CaptureMatchArchive("start");
        }

        private void EnsureMatchArchive()
        {
            if(matchArchiveMode!=ArchiveMode)BeginMatchArchive();
        }

        private MatchArchive.Step SnapshotMatchArchive(string phase,bool includeDraft=false)
        {
            var rows=Lanes();
            int tick=Mathf.Clamp(pendingPreviewTick>=0?pendingPreviewTick:CaptureParameterTick(),0,ArenaSimulation.MaxRecordedTick);
            // Parameter previews can be captured without committing them to the live layout.
            if(includeDraft&&SelectedCard)
            {
                if(gizmoDragging&&gizmoLane==lane&&gizmoIndex==selected)
                    rows=DraftLanes(rows,laneSides[lane]==0?-1:1,laneSlots[lane],selected,CurrentGizmoDraftCard());
                else if(scalarDragging&&scalarIndex>=0)
                    rows=DraftLanes(rows,laneSides[lane]==0?-1:1,laneSlots[lane],selected,
                        WithFieldValue(cards[lane][selected],scalarIndex,scalarPreview));
            }
            bool revealedOnline=onlineMode&&onlineState?.status=="finished";
            int visible=!onlineMode||revealedOnline?MatchArchive.Both:onlineSide<0?MatchArchive.Blue:MatchArchive.Amber;
            int ready=onlineMode?(SideCommitted(onlineState,-1)?MatchArchive.Blue:0)|(SideCommitted(onlineState,1)?MatchArchive.Amber:0):0;
            bool final=phase=="final";
            string result=final?verdict.ToString():"Pending";
            string state=onlineMode&&(onlineState?.resultState is "pending" or "agreed" or "different")?onlineState.resultState:"";
            int[] blueHand=randomHandMode&&dealtHands?.Length==2?dealtHands[0]:null;
            int[] amberHand=randomHandMode&&dealtHands?.Length==2?dealtHands[1]:null;
            return MatchArchive.Snapshot(phase,Mathf.Max(1,localTurn.Number),onlineMode?Mathf.Max(0,onlineState?.revision??0):0,
                onlineMode?onlineSide:localTurn.Side==0?-1:1,visible,ready,
                Mathf.Clamp(localTurn.Remaining,0,LocalTurn.Duration),rows,tick,loopInTick,loopOutTick,blueHand,amberHand,result,state);
        }

        private void CaptureMatchArchive(string phase)
        {
            if(!hotseatMode||matchArchiveFault)return;
            try
            {
                var step=SnapshotMatchArchive(phase);
                int extra=Encoding.UTF8.GetByteCount(JsonUtility.ToJson(step))+1;
                if(matchArchiveHistory.Count>=MatchArchive.MaxSteps||matchArchiveBytes>MatchArchive.MaxBytes-extra-512)
                {matchArchiveFault=true;return;}
                matchArchiveHistory.Add(step);matchArchiveBytes+=extra;
            }
            catch(Exception ex)
            {matchArchiveFault=true;Debug.LogWarning("Order archive capture: "+ex.GetType().Name);}
        }

        private void CaptureMatchArchiveTurn()
        {
            if(!hotseatMode||onlineMode)return;
            EnsureMatchArchive(); CaptureMatchArchive("committed");
        }

        private void CaptureMatchArchiveOnline()
        {
            if(!onlineMode)return;
            EnsureMatchArchive();
            CaptureMatchArchive(onlineState.status=="finished"?"revealed":
                onlineState.status=="waiting"?"waiting":onlineState.blueReady||onlineState.amberReady?"ready":"start");
            // Protocol 2 hides authoritative card payloads until the reveal.
            // A ready flag is an observation, not proof this locally visible
            // draft was the server's committed layout (e.g. deadline fallback).
        }

        private void CaptureMatchArchiveFinished()
        {
            if(!hotseatMode||!reveal||verdict==RoundVerdict.Pending||matchArchiveFinal)return;
            EnsureMatchArchive();CaptureMatchArchive("final");matchArchiveFinal=true;
            RememberCompletedLocalCustomArchive();
        }

        private static bool TryCompletedLocalCustomArchive(string json,out MatchArchive.Imported archive)
        {
            archive=null;
            if(string.IsNullOrEmpty(json)||Encoding.UTF8.GetByteCount(json)>CompletedLocalArchiveMaxBytes||
                !MatchArchive.TryDecode(json,out var decoded)||!TryArchivedLocalStartingHand(decoded,out _,out _))return false;
            if(!(decoded.File.current.phase=="final"))return false;
            archive=decoded;
            return true;
        }

        private void RememberCompletedLocalCustomArchive()
        {
            if(onlineMode||!localCustomHandMode||!matchArchiveFinal||matchArchiveFault||presetTestFolder!=null)return;
            try
            {
                string json=CurrentMatchArchive();
                // The exact initial and final archive steps are enough to repeat the hand.
                // Large histories remain available through the normal archive export.
                if(Encoding.UTF8.GetByteCount(json)>CompletedLocalArchiveMaxBytes)
                    json=MatchArchive.Encode(new MatchArchive.Document{
                        mode=ArchiveMode,hasSeed=false,seed=0,
                        history=new[]{matchArchiveHistory[0]},current=SnapshotMatchArchive("final")});
                if(!TryCompletedLocalCustomArchive(json,out _))
                {ArchiveNotice("Не удалось запомнить последний матч. Можно сохранить файл.");return;}
                PlayerPrefs.SetString(CompletedLocalArchiveKey,json);
                PlayerPrefs.Save();
                ArchiveNotice("Последний локальный матч сохранён на устройстве.");
            }
            catch(Exception ex)
            {ArchiveNotice("Не удалось запомнить последний матч. Можно сохранить файл.");Debug.LogWarning("Order local archive: "+ex.GetType().Name);}
        }

        private bool OpenRememberedLocalCustomArchive()
        {
            if(onlineMode||hotseatMode||lessonOpen||menuPage!=MenuPage.MatchArchive)return false;
            string json=PlayerPrefs.GetString(CompletedLocalArchiveKey,"");
            if(!TryCompletedLocalCustomArchive(json,out _))
            {ArchiveNotice("Нет подходящего завершённого локального матча.");return false;}
            return ParseMatchArchive(json);
        }

        private string CurrentMatchArchive()
        {
            if(!hotseatMode||matchArchiveFault)throw new InvalidDataException("Match history unavailable");
            // Export is read-only: do not append another history entry, commit a
            // draft, change the replay or touch the room API.
            bool final=cast!=null&&reveal&&verdict!=RoundVerdict.Pending;
            return MatchArchive.Encode(new MatchArchive.Document{
                mode=ArchiveMode,hasSeed=!onlineMode&&randomHandMode&&!localCustomHandMode,
                seed=!onlineMode&&randomHandMode&&!localCustomHandMode?matchArchiveSeed:0,
                history=matchArchiveMode==ArchiveMode?matchArchiveHistory.ToArray():Array.Empty<MatchArchive.Step>(),
                current=SnapshotMatchArchive(final?"final":"draft",true)});
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int OrderArchiveDownload(string name,string content);
        [DllImport("__Internal")] private static extern int OrderArchivePick(int maxBytes);
        [DllImport("__Internal")] private static extern int OrderArchivePoll();
        [DllImport("__Internal")] private static extern int OrderArchiveCopy(IntPtr buffer,int size);
#endif
        private void ArchiveNotice(string text)
        {
            archiveMessage=text;archiveMessageUntil=Time.unscaledTime+6f;
        }

        private void ExportCurrentMatch()
        {
            if(!hotseatMode)return;
            try
            {
                string json=CurrentMatchArchive();
                string name="order-match-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".order.json";
#if UNITY_WEBGL && !UNITY_EDITOR
                if(OrderArchiveDownload(name,json)!=1)throw new IOException("Browser download");
                ArchiveNotice("Файл матча передан браузеру.");
#else
                string folder=Path.Combine(PresetFolder,"match-exports");Directory.CreateDirectory(folder);
                string file=Path.Combine(folder,name);
                using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {byte[] bytes=new UTF8Encoding(false).GetBytes(json);stream.Write(bytes,0,bytes.Length);}
                ArchiveNotice("Файл: "+file);
#if UNITY_EDITOR
                UnityEditor.EditorUtility.RevealInFinder(file);
#endif
#endif
            }
            catch(Exception ex){ArchiveNotice("Сохранить матч не удалось. Игра не изменена.");Debug.LogWarning("Order archive export: "+ex.GetType().Name);}
        }

        private bool ParseMatchArchive(string json)
        {
            if(hotseatMode||!MatchArchive.TryDecode(json,out var candidate))
            {ArchiveNotice("Неверный или несовместимый файл матча.");return false;}
            importedMatch=candidate;archiveBackupDone=false;matchArchiveScroll=Vector2.zero;
            archivePreviewIndex=-1;archivePreviewLines=Array.Empty<string>();archivePreviewScroll=Vector2.zero;
            ArchiveNotice("Выбери шаг матча.");return true;
        }

        private void ImportMatchArchiveFile(string path)
        {
            if(hotseatMode||string.IsNullOrWhiteSpace(path))return;
            try
            {
                if(new FileInfo(path).Length>MatchArchive.MaxBytes)throw new InvalidDataException("Large archive");
                ParseMatchArchive(File.ReadAllText(path,new UTF8Encoding(false,true)));
            }
            catch(Exception){ArchiveNotice("Не удалось прочитать файл. Песочница не изменена.");}
        }

        private void PickMatchArchive()
        {
            if(hotseatMode)return;
#if UNITY_WEBGL && !UNITY_EDITOR
            if(OrderArchivePick(MatchArchive.MaxBytes)!=1)ArchiveNotice("Не удалось открыть выбор файла.");
#elif UNITY_EDITOR
            ImportMatchArchiveFile(UnityEditor.EditorUtility.OpenFilePanel("Открыть файл матча",PresetFolder,"json"));
#else
            ImportMatchArchiveFile(matchArchivePath);
#endif
        }

        private void PollMatchArchiveImport()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            int size=OrderArchivePoll();
            if(size==0||size==-1)return;
            if(size<0){if(size!=-2)ArchiveNotice("Файл не прочитан или слишком велик.");return;}
            if(size>MatchArchive.MaxBytes)return;
            var bytes=new byte[size];
            var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try
            {
                if(OrderArchiveCopy(pin.AddrOfPinnedObject(),size)!=size)throw new IOException();
                if(!hotseatMode)ParseMatchArchive(new UTF8Encoding(false,true).GetString(bytes));
            }
            catch(Exception){ArchiveNotice("Не удалось прочитать файл.");}
            finally{pin.Free();}
#endif
        }

        private bool ApplyMatchArchiveStep(int index)
        {
            if(hotseatMode||importedMatch==null||index<0||index>=importedMatch.Scenarios.Length)return false;
            var saved=importedMatch.Scenarios[index];
            var prior=CurrentScenario("Песочница до импорта");
            prior=new SandboxPresets.Scenario(prior.Title,EditHistory.Copy(prior.Lanes),prior.Tick,
                loopInTick:prior.LoopInTick,loopOutTick:prior.LoopOutTick);
            bool changed=false;
            try
            {
                // A portable import never discards the old sandbox, even if the
                // user immediately edits and triggers its ordinary autosave.
                if(!archiveBackupDone)
                {
                    SandboxPresets.Write(Path.Combine(PresetFolder,"scenario-before-import-"+Guid.NewGuid().ToString("N")+".json"),
                        prior,replace:false);
                    archiveBackupDone=true;
                }
                loadingPreset=true;
                try
                {
                    changed=true;ApplySavedRows(saved.Lanes);loopInTick=saved.LoopInTick;loopOutTick=saved.LoopOutTick;
                    Refresh();PreservePreviewTick(saved.Tick);UpdateReplayFrame();
                }
                finally{loadingPreset=false;}
                WarnPhysicsVersion(saved);
                SaveLastSession(committedEdit:true);
                if(!loadedDifferentPhysics)
                {
                    var step=importedMatch.At(index);
                    PresetNotice(step.visibleSides==MatchArchive.Both?"Шаг открыт в песочнице.":
                        "Шаг открыт. Скрытые карты соперника неизвестны.",8);
                }
                resumeAfterMenu=false;ClosePauseMenu();return true;
            }
            catch(Exception ex)
            {
                if(changed)
                {
                    loadingPreset=true;
                    try{ApplySavedRows(prior.Lanes);loopInTick=prior.LoopInTick;loopOutTick=prior.LoopOutTick;
                        Refresh();PreservePreviewTick(prior.Tick);UpdateReplayFrame();}
                    catch(Exception recovery){Debug.LogWarning("Order archive restore: "+recovery.GetType().Name);}
                    finally{loadingPreset=false;}
                }
                ArchiveNotice("Не удалось открыть шаг.");Debug.LogWarning("Order archive import: "+ex.GetType().Name);return false;
            }
        }

        internal bool VerifyMatchArchiveCapture(string folder)
        {
            presetTestFolder=folder;
            var prior=EditHistory.Copy(Lanes());
            try
            {
                StartHotseat(randomHand:true);
                var blue=sideLanes[0][0];
                var kind=AvailableCardCount(0,CardKind.CreateCube)>0?CardKind.CreateCube:CardKind.CreateSphere;
                if(!InsertAt(blue,0,new Card(kind)))return false;
                EndLocalTurn();
                var amber=sideLanes[1][0];
                var other=AvailableCardCount(1,CardKind.CreateCube)>0?CardKind.CreateCube:CardKind.CreateSphere;
                if(!InsertAt(amber,0,new Card(other)))return false;
                var observed=EditHistory.Copy(Lanes());
                int turn=localTurn.Number, historyCount=matchArchiveHistory.Count;
                string saved=CurrentMatchArchive();
                if(!MatchArchive.TryDecode(saved,out var matchFile)||!matchFile.File.hasSeed||
                    matchFile.File.seed!=matchArchiveSeed||matchFile.File.history.Length!=2||
                    matchFile.File.history[0].phase!="start"||matchFile.File.history[1].phase!="committed"||
                    !SameLanes(matchFile.Scenarios[2].Lanes,observed)||
                    matchFile.Scenarios[1].Lanes.Single(l=>l.Side==1).Whites.Count!=0||
                    CurrentMatchArchive()!=saved||historyCount!=matchArchiveHistory.Count||
                    localTurn.Number!=turn||!SameLanes(observed,Lanes()))return false;
                EndLocalTurn();
                if(!MatchArchive.TryDecode(CurrentMatchArchive(),out var later)||
                    later.File.history.Length!=3||later.File.history[2].actor!=1)return false;
                ReturnToSandbox();
                if(!SameLanes(prior,Lanes())||!ParseMatchArchive(saved)||!ApplyMatchArchiveStep(1)||
                    !SameLanes(matchFile.Scenarios[1].Lanes,Lanes()))return false;
                if(Directory.GetFiles(folder,"scenario-before-import-*.json").Length!=1)return false;

                // Protocol 2 exposes only the client's own cards until final reveal.
                StartHotseat();onlineMode=true;onlineSide=-1;onlineState=null;
                onlineToken="TEST_ONLY_TOKEN_NEVER_EXPORT";
                const string code="ABC123DEF0";
                ApplyOnlineState(new OnlineRoomState{code=code,status="planning",revision=2,deadlineUnixMs=60000});
                if(!InsertAt(sideLanes[0][0],0,new Card(CardKind.CreateCube)))return false;
                ApplyOnlineState(new OnlineRoomState{code=code,status="planning",revision=3,blueReady=true,deadlineUnixMs=60000});
                string mid=CurrentMatchArchive();
                if(mid.Contains(code)||mid.Contains(onlineToken)||!MatchArchive.TryDecode(mid,out var partial)||
                    partial.File.current.visibleSides!=MatchArchive.Blue||
                    partial.File.current.readySides!=MatchArchive.Blue||partial.File.history.Length!=2||partial.File.history[1].phase!="ready")return false;
                string Packet(int side,CardKind card)=>SandboxPresets.Encode(new SandboxPresets.Scenario("Online",
                    new[]{new Lane(side,0,new[]{new Card(card)})},0));
                ApplyOnlineState(new OnlineRoomState{code=code,status="finished",revision=4,blueReady=true,amberReady=true,
                    blue=Packet(-1,CardKind.CreateCube),amber=Packet(1,CardKind.CreateSphere),transcriptHash="test"});
                reveal=true;verdict=RoundVerdict.LeftWins;CaptureMatchArchiveFinished(); // finalized replay hook
                string final=CurrentMatchArchive();
                bool ok=MatchArchive.TryDecode(final,out var complete)&&complete.File.history.Length==4&&
                    complete.File.current.phase=="final"&&complete.File.current.result=="LeftWins"&&
                    complete.File.current.visibleSides==MatchArchive.Both&&
                    complete.Scenarios.Last().Lanes.Single(l=>l.Side==1).Whites[0].Kind==CardKind.CreateSphere&&
                    !final.Contains(code)&&!final.Contains(onlineToken);
                return ok;
            }
            finally
            {
                if(hotseatMode)ReturnToSandbox();
                loadingPreset=true;
                try{ApplySavedRows(prior);Refresh();}
                finally{loadingPreset=false;presetTestFolder=null;}
            }
        }

        internal static Rect MatchArchiveExportRect(float left)=>new(left+113,28,148,32);
        private void DrawMatchArchiveExport(float left)
        {
            if(!hotseatMode)return;
            var r=MatchArchiveExportRect(left);
            if(Button(r,Icon.Save,cast!=null&&reveal?"Сохранить итог":"Сохранить матч",Tile,Parchment,true,12))ExportCurrentMatch();
            RequestHudTooltip(r,"Экспорт истории и текущей раскладки в файл");
            if(Time.unscaledTime<archiveMessageUntil)
                Label(new Rect(r.x,r.yMax+2,300,24),archiveMessage,11,Parchment);
        }

        // The archive stores actual stock at each step. Only the exact
        // initial, fully visible, unseeded local/AI stock can seed a NEW
        // local custom match. Never reconstruct it from a random seed, later
        // step, hidden/online hand or today's unrestricted sandbox.
        private static bool TryArchivedLocalStartingHand(MatchArchive.Imported archive,out int[] stock,out bool artificial)
        {
            stock=null;artificial=false;
            var file=archive?.File;
            if(file==null||file.hasSeed||(file.mode!="local"&&file.mode!="ai")||
                file.history==null||file.history.Length==0)return false;
            var first=file.history[0];
            if(first==null||first.phase!="start"||first.turn!=1||first.revision!=0||
                first.visibleSides!=MatchArchive.Both||
                !ValidLocalStartingStock(first.blueHand)||!ValidLocalStartingStock(first.amberHand)||
                !System.Linq.Enumerable.SequenceEqual(first.blueHand,first.amberHand))return false;
            stock=(int[])first.blueHand.Clone();
            artificial=file.mode=="ai";
            return true;
        }

        private bool OpenArchivedLocalCustomHandSetup()
        {
            if(menuPage!=MenuPage.MatchArchive||hotseatMode||lessonOpen||onlineMode||
                !TryArchivedLocalStartingHand(importedMatch,out var stock,out var artificial))return false;
            localCustomHandDraft=stock;
            // Preserve the saved slot label without replacing the archived hand.
            localCustomPresetName=ReadLocalCustomPresetName(localCustomPresetSlot);
            localCustomPresetNotice="Рука из архива · не сохранена";
            localCustomHandReturn=MenuPage.MatchArchive;
            localCustomHandArtificial=artificial;
            SwitchMenuPage(MenuPage.LocalCustomHandSetup);
            return true;
        }

        // Editor smoke only. Exercise the same real local spend, archive,
        // import, setup and new-match path as the user, without writing files/prefs.
        private bool VerifyArchivedLocalRepeatAfterSpend()
        {
            var previousImport=importedMatch;
            bool previousBackup=archiveBackupDone;
            var previousScroll=matchArchiveScroll;
            int previousIndex=archivePreviewIndex;
            var previousLines=archivePreviewLines;
            var previousPreviewScroll=archivePreviewScroll;
            try
            {
                var initial=LocalStartingHandPreset(false);
                if(!StartLocalCustomHotseat(false,initial)||aiMode||onlineMode)return false;
                string originalToken=turnToken;
                int blue=sideLanes[0][0];
                var kind=AvailableCardCount(0,CardKind.CreateCube)>0?CardKind.CreateCube:CardKind.CreateSphere;
                if(!InsertAt(blue,0,new Card(kind))||HandRemaining(0)!=StartingHandSize-1)return false;
                EndLocalTurn();
                string saved=CurrentMatchArchive();
                if(!MatchArchive.TryDecode(saved,out var spent)||spent.File.history.Length!=2||
                    spent.File.history[0].phase!="start"||spent.File.history[1].phase!="committed"||
                    spent.Scenarios[1].Lanes.Single(l=>l.Side==-1).Whites.Count!=1||
                    spent.File.hasSeed||localTurn.Number!=2)return false;
                // Synthetic completed document from the same captured archive. This tests
                // validation and exact initial stock independently of real PlayerPrefs.
                if(TryCompletedLocalCustomArchive(saved,out _)||!MatchArchive.TryDecode(saved,out var finished))return false;
                finished.File.current.phase="final";finished.File.current.result="LeftWins";
                string finishedJson=MatchArchive.Encode(finished.File);
                if(!TryCompletedLocalCustomArchive(finishedJson,out var remembered)||
                    !TryArchivedLocalStartingHand(remembered,out var rememberedStock,out var rememberedAi)||rememberedAi||
                    !System.Linq.Enumerable.SequenceEqual(rememberedStock,initial))return false;
                finished.File.hasSeed=true;
                if(TryCompletedLocalCustomArchive(MatchArchive.Encode(finished.File),out _))return false;
                finished.File.hasSeed=false;finished.File.mode="online";
                if(TryCompletedLocalCustomArchive(MatchArchive.Encode(finished.File),out _))return false;
                // Defensive mask test on the detached synthetic decoded
                // object; never mutate an imported or current game snapshot.
                var committed=spent.File.history[1];
                committed.visibleSides=MatchArchive.Amber;
                if(!TryArchivedLocalPreviewLines(spent,1,out var masked)||
                    masked.Any(line=>line.StartsWith("Синие",StringComparison.Ordinal)))return false;
                committed.visibleSides=MatchArchive.Both;
                spent.File.mode="online";
                if(TryArchivedLocalPreviewLines(spent,1,out _))return false;
                spent.File.mode="local";
                var activeBefore=EditHistory.Copy(Lanes());
                var activeReplay=CurrentReplay;
                if(SelectArchivedLocalPreview(1)||!SameLanes(activeBefore,Lanes())||
                    !ReferenceEquals(activeReplay,CurrentReplay)||localTurn.Number!=2)return false;
                ReturnToSandbox();
                if(!ParseMatchArchive(saved)||archivePreviewIndex!=-1)return false;
                SwitchMenuPage(MenuPage.MatchArchive);
                var previewBefore=EditHistory.Copy(Lanes());
                var previewReplay=CurrentReplay;
                if(!SelectArchivedLocalPreview(1)||archivePreviewIndex!=1||
                    !archivePreviewLines.Any(line=>line.EndsWith(CardLabel(kind),StringComparison.Ordinal))||
                    !ReferenceEquals(previewReplay,CurrentReplay)||!SameLanes(previewBefore,Lanes())||
                    archiveBackupDone||menuPage!=MenuPage.MatchArchive)return false;
                SwitchMenuPage(MenuPage.SingleSetup);
                SwitchMenuPage(MenuPage.MatchArchive);
                if(archivePreviewIndex!=1||!ReferenceEquals(previewReplay,CurrentReplay)||
                    !SameLanes(previewBefore,Lanes())||archiveBackupDone)return false;
                if(ParseMatchArchive("invalid")||archivePreviewIndex!=1)return false;
                if(!OpenArchivedLocalCustomHandSetup()||menuPage!=MenuPage.LocalCustomHandSetup||
                    localCustomHandReturn!=MenuPage.MatchArchive||localCustomHandArtificial||
                    !System.Linq.Enumerable.SequenceEqual(localCustomHandDraft,initial))return false;
                if(!StartLocalCustomHotseat(localCustomHandArtificial,localCustomHandDraft))return false;
                return hotseatMode&&localCustomHandMode&&!aiMode&&!onlineMode&&!MenuIsOpen&&
                    localTurn.Number==1&&localTurn.Side==0&&turnToken!=originalToken&&
                    HandRemaining(0)==StartingHandSize&&HandRemaining(1)==StartingHandSize&&
                    System.Linq.Enumerable.SequenceEqual(dealtHands[0],initial)&&
                    System.Linq.Enumerable.SequenceEqual(dealtHands[1],initial)&&
                    !ReferenceEquals(dealtHands[0],dealtHands[1])&&
                    System.Linq.Enumerable.All(Lanes(),l=>l.Whites.Count==0)&&
                    MatchArchive.TryDecode(CurrentMatchArchive(),out var fresh)&&
                    !fresh.File.hasSeed&&fresh.File.history.Length==1&&fresh.File.history[0].phase=="start";
            }
            finally
            {
                if(hotseatMode)ReturnToSandbox();
                if(MenuIsOpen)ClosePauseMenu();
                importedMatch=previousImport;archiveBackupDone=previousBackup;matchArchiveScroll=previousScroll;
                archivePreviewIndex=previousIndex;archivePreviewLines=previousLines;archivePreviewScroll=previousPreviewScroll;
            }
        }

        // Synthetic decoded archive from the existing runtime smoke, never a
        // real archive read. Verify copied stock and refusal of ambiguous modes.
        private static bool VerifyArchivedLocalStartingHand(MatchArchive.Imported archive,int[] expected)
        {
            if(!TryArchivedLocalStartingHand(archive,out var restored,out var artificial)||
                !artificial||!System.Linq.Enumerable.SequenceEqual(restored,expected))return false;
            restored[(int)CardKind.Push]++;
            if(!TryArchivedLocalStartingHand(archive,out var unchanged,out _)||
                !System.Linq.Enumerable.SequenceEqual(unchanged,expected))return false;
            var file=archive.File;
            var first=file.history[0];
            var originalAmber=first.amberHand;
            var originalCurrent=file.current.blueHand;
            var originalHistory=file.history;
            try
            {
                file.current.blueHand=LocalStartingHandPreset(true);
                if(!TryArchivedLocalStartingHand(archive,out var fromStart,out _)||
                    !System.Linq.Enumerable.SequenceEqual(fromStart,expected))return false;
                file.hasSeed=true;
                if(TryArchivedLocalStartingHand(archive,out _,out _))return false;
                file.hasSeed=false;
                file.mode="online";
                if(TryArchivedLocalStartingHand(archive,out _,out _))return false;
                file.mode="ai";
                file.history=Array.Empty<MatchArchive.Step>();
                if(TryArchivedLocalStartingHand(archive,out _,out _))return false;
                file.history=originalHistory;
                first.amberHand=LocalStartingHandPreset(true);
                if(TryArchivedLocalStartingHand(archive,out _,out _))return false;
                first.amberHand=originalAmber;
                first.visibleSides=MatchArchive.Blue;
                return !TryArchivedLocalStartingHand(archive,out _,out _);
            }
            finally
            {
                file.hasSeed=false;file.mode="ai";file.history=originalHistory;first.visibleSides=MatchArchive.Both;
                first.amberHand=originalAmber;file.current.blueHand=originalCurrent;
            }
        }

        // A decoded local archive exposes only its recorded visible rows.
        // Show card names in lane order, not a simulated or modified replay.
        private static bool TryArchivedLocalPreviewLines(MatchArchive.Imported archive,int index,out string[] lines)
        {
            lines=Array.Empty<string>();
            if(archive==null||(archive.File.mode!="local"&&archive.File.mode!="ai")||
                index<0||index>=archive.Scenarios.Length)return false;
            var step=archive.At(index);
            var result=new List<string>();
            foreach(var row in archive.Scenarios[index].Lanes)
            {
                if((step.visibleSides&(row.Side<0?MatchArchive.Blue:MatchArchive.Amber))==0)continue;
                string prefix=(row.Side<0?"Синие":"Янтарные")+$" · ряд {row.Slot+1}";
                if(row.Whites.Count==0)result.Add(prefix+" · пусто");
                for(int cardIndex=0;cardIndex<row.Whites.Count;cardIndex++)
                {
                    var card=row.Whites[cardIndex];
                    string label=card.Kind==CardKind.Function&&card.Function!=null?
                        $"ƒ {card.Function.Name} ×{card.Function.Repeat}":CardLabel(card.Kind);
                    result.Add(prefix+$" · {cardIndex+1}. "+label);
                }
            }
            lines=result.ToArray();
            return true;
        }

        private bool SelectArchivedLocalPreview(int index)
        {
            if(hotseatMode||onlineMode||lessonOpen||menuPage!=MenuPage.MatchArchive||
                !TryArchivedLocalPreviewLines(importedMatch,index,out var lines))return false;
            archivePreviewIndex=index;
            archivePreviewLines=lines;
            archivePreviewScroll=Vector2.zero;
            return true;
        }

        private void DrawArchivedLocalPreview(Rect panel)
        {
            float y=panel.yMax-256f;
            Label(new Rect(panel.x+20,y,panel.width-40,22),
                archivePreviewIndex>=0?$"Шаг {archivePreviewIndex+1} · просмотр без изменения песочницы":
                    "Выбери шаг для просмотра",13,Parchment,TextAnchor.MiddleCenter);
            var viewport=new Rect(panel.x+20,y+26f,panel.width-40,116f);
            var inner=new Rect(0,0,viewport.width-16,Mathf.Max(viewport.height,archivePreviewLines.Length*21f));
            archivePreviewScroll=GUI.BeginScrollView(viewport,archivePreviewScroll,inner);
            int first=Mathf.Max(0,Mathf.FloorToInt(archivePreviewScroll.y/21f));
            int end=Mathf.Min(archivePreviewLines.Length,first+Mathf.CeilToInt(viewport.height/21f)+2);
            for(int i=first;i<end;i++)
                Label(new Rect(0,i*21f,inner.width-2,20f),archivePreviewLines[i],12,Muted);
            GUI.EndScrollView();
            if(Button(new Rect(panel.x+20,y+148f,panel.width-40,34f),"Открыть в песочнице",
                Tile,Parchment,archivePreviewIndex>=0)&&ApplyMatchArchiveStep(archivePreviewIndex))return;
        }

        private void DrawMatchArchiveMenu(Rect panel)
        {
            MenuTitle(panel,"История матча");
#if !UNITY_WEBGL && !UNITY_EDITOR
            GUI.SetNextControlName("OrderArchivePath");
            matchArchivePath=TextBox(new Rect(panel.x+20,panel.y+58,panel.width-40,30),matchArchivePath,512,12);
#endif
            if(Button(new Rect(panel.x+20,panel.y+94,panel.width-40,34),Icon.Folder,"Открыть файл",Lively,Letter,true,14))PickMatchArchive();
            if(Button(new Rect(panel.x+20,panel.y+134,panel.width-40,34),
                "Последний локальный матч (рука)",Tile,Parchment,PlayerPrefs.HasKey(CompletedLocalArchiveKey)))
                OpenRememberedLocalCustomArchive();
            bool canRepeat=TryArchivedLocalStartingHand(importedMatch,out _,out _);
            if(canRepeat&&Button(new Rect(panel.x+20,panel.y+174,panel.width-40,34),
                "Повторить стартовую руку",Tile,Parchment,true)&&OpenArchivedLocalCustomHandSetup())return;
            bool localPreview=HasLocalArchivePreview;
            float listTop=canRepeat?214f:174f;
            var viewport=new Rect(panel.x+20,panel.y+listTop,panel.width-40,
                Mathf.Max(36,panel.height-listTop-(localPreview?264f:66f)));
            if(importedMatch==null)Label(viewport,"Здесь появятся ходы сохранённого матча",12,Muted,TextAnchor.MiddleCenter);
            else
            {
                var n=importedMatch.Scenarios.Length;
                var inner=new Rect(0,0,viewport.width-16,Mathf.Max(viewport.height,n*29));
                matchArchiveScroll=GUI.BeginScrollView(viewport,matchArchiveScroll,inner);
                int chosen=-1;
                int first=Mathf.Max(0,Mathf.FloorToInt(matchArchiveScroll.y/29f));
                int end=Mathf.Min(n,first+Mathf.CeilToInt(viewport.height/29f)+2);
                for(int i=first;i<end;i++)
                {
                    var s=importedMatch.At(i);
                    string phase=s.phase=="final"?"Итог":s.phase=="draft"?"Черновик":s.phase=="revealed"?"Раскрытие":
                        s.phase=="committed"?"Ход":s.phase=="ready"?"Готовность":s.phase=="waiting"?"Ожидание":"Начало";
                    string detail=s.phase=="final"?(s.result=="LeftWins"?"синие":s.result=="RightWins"?"янтарные":"ничья"):
                        s.visibleSides!=MatchArchive.Both?"скрыто":"";
                    string info=$"{i+1}. {phase} {s.turn}"+(detail.Length>0?" · "+detail:"");
                    bool active=localPreview&&archivePreviewIndex==i;
                    if(Button(new Rect(0,i*29,inner.width-2,27),info,active?Lively:Tile,
                        active?Letter:Parchment,true))chosen=i;
                }
                GUI.EndScrollView();
                if(chosen>=0)
                {
                    if(localPreview)SelectArchivedLocalPreview(chosen);
                    else if(ApplyMatchArchiveStep(chosen))return;
                }
            }
            if(localPreview)
            {
                DrawArchivedLocalPreview(panel);
                if(menuPage!=MenuPage.MatchArchive)return;
            }
            if(Time.unscaledTime<archiveMessageUntil)
                Label(new Rect(panel.x+8,panel.yMax-(localPreview?70f:60f),panel.width-16,localPreview?20f:24f),
                    archiveMessage,11,Parchment,TextAnchor.MiddleCenter);
            if(Button(new Rect(panel.x+20,panel.yMax-46,panel.width-40,34),Icon.Left,"Назад",Tile,Parchment,true))SwitchMenuPage(MenuPage.SingleSetup);
        }
    }
}
