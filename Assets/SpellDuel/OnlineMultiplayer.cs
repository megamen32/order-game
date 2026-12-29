using System;
using System.Collections;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        [Serializable] private sealed class OnlineVersion
        {
            public int protocol=2;
            public string engineVersion=SandboxPresets.EngineVersion, physicsVersion=SandboxPresets.PhysicsVersion;
            public bool isPublic;
            public string roomName="",cardMode="all";
        }
        [Serializable] internal sealed class DirectoryRoom
        {
            public string code,name;
            public int players,capacity;
        }
        [Serializable] private sealed class DirectoryReply { public DirectoryRoom[] rooms; }
        private bool roomPublic=true, directoryRequested;
        private string roomName="";
        private DirectoryRoom[] directoryRooms=Array.Empty<DirectoryRoom>();
        private Vector2 directoryScroll;

        internal static DirectoryRoom[] ParseRoomDirectory(string json)
        {
            var response=JsonUtility.FromJson<DirectoryReply>(json);
            return (response?.rooms ?? Array.Empty<DirectoryRoom>()).Where(r=>
                r!=null&&OnlineCodeValid(r.code)&&r.players==1&&r.capacity==2&&
                !string.IsNullOrWhiteSpace(r.name)&&r.name.Length<=40).Take(128).ToArray();
        }

        [Serializable] private sealed class OnlineTurn
        {
            public int revision;
            public string scenario;
        }
        [Serializable] private sealed class OnlineResult
        {
            public string transcriptHash,verdict;
        }
        [Serializable] internal sealed class OnlineRoomState
        {
            public string code,status,blue,amber,transcriptHash,resultState,result,cardMode;
            public string[] hand;
            public int revision,activeSide;
            public bool blueReady,amberReady;
            public long deadlineUnixMs,serverTimeUnixMs;
        }
        [Serializable] private sealed class OnlineJoin
        {
            public string token;
            public int side;
            public OnlineRoomState state;
        }
        [Serializable] private sealed class OnlineError { public string error; }
        private bool onlineMode,onlineBusy,onlineSubmitting,onlineLost,onlineResultSent,onlineFinalStarted;
        private int onlineSide,onlineGeneration;
        private bool onlineRandomRequested;
        private string OnlineRequestedCardMode=>onlineRandomRequested?"random":"all";
        private OnlineRoomState onlineState;
        private string onlineToken,onlineBaseUrl,onlineCodeInput="",onlineNotice="";
        private string onlineEndpointInput;
        private double onlineDeadline,onlineNextPoll;
        internal static bool SideCommitted(OnlineRoomState state,int side)=>
            state!=null&&(side==-1?state.blueReady:side==1&&state.amberReady);
        internal static bool CanPlanOnline(OnlineRoomState state,int side)=>
            (side==-1||side==1)&&state?.status=="planning"&&!SideCommitted(state,side);
        private bool OnlineOwnTurn=>onlineMode&&!onlineLost&&!onlineSubmitting&&CanPlanOnline(onlineState,onlineSide);
        private int OnlineLocalSide=>onlineSide<0?0:1;
        private bool OnlineOpponentReady=>SideCommitted(onlineState,-onlineSide);
        private bool OnlineCanEdit(int side)=>OnlineOwnTurn && side==(onlineSide<0?0:1);

        internal static bool OnlineCodeValid(string code)=>code!=null&&code.Length==10&&code.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');

#if ORDER_LOCAL_WEB_ACCEPTANCE
        private const bool LocalWebAcceptanceBuild=true;
#else
        private const bool LocalWebAcceptanceBuild=false;
#endif
        internal static bool TryOnlineBase(string text,out string baseUrl)=>
            TryOnlineBaseForPage(text,Application.absoluteURL,Application.isEditor,LocalWebAcceptanceBuild,out baseUrl);

        internal static bool TryOnlineBaseForPage(string text,string pageUrl,bool editor,bool acceptanceBuild,out string baseUrl)
        {
            baseUrl=null;
            if(!Uri.TryCreate(text?.Trim(),UriKind.Absolute,out var uri)||!string.IsNullOrEmpty(uri.UserInfo)||
                !string.IsNullOrEmpty(uri.Query)||!string.IsNullOrEmpty(uri.Fragment))return false;
            // The browser's own loopback preview may use its exact same HTTP
            // origin. Production pages still cannot select any HTTP endpoint,
            // including loopback on another authority or ordinary LAN hosts.
#if ORDER_LOCAL_WEB_ACCEPTANCE || UNITY_EDITOR
            bool localPreview=acceptanceBuild&&uri.Scheme==Uri.UriSchemeHttp&&uri.IsLoopback&&uri.AbsolutePath=="/"&&
                Uri.TryCreate(pageUrl,UriKind.Absolute,out var page)&&page.Scheme==Uri.UriSchemeHttp&&
                page.IsLoopback&&string.IsNullOrEmpty(page.UserInfo)&&
                page.GetLeftPart(UriPartial.Authority).Equals(uri.GetLeftPart(UriPartial.Authority),StringComparison.OrdinalIgnoreCase);
#else
            const bool localPreview=false;
#endif
            if(uri.Scheme!=Uri.UriSchemeHttps&&!(editor&&uri.IsLoopback&&uri.Scheme==Uri.UriSchemeHttp)&&!localPreview)return false;
            baseUrl=uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
            return true;
        }

        internal static bool TryOnlineSide(string json,int side,out Lane[] rows)
        {
            rows=null;
            if(side!=-1&&side!=1||!SandboxPresets.TryDecode(json,out var scenario,requireBothSides:false)||
                SandboxPresets.IsDifferentPhysics(scenario)||scenario.Tick!=0||scenario.LoopInTick>=0||scenario.LoopOutTick>=0||
                scenario.Lanes.Any(l=>l.Side!=side)||scenario.Lanes.Length>8||
                scenario.Lanes.Sum(l=>l.Whites.Count)>128)return false;
            rows=scenario.Lanes;
            return true;
        }

        internal static string DefaultOnlineEndpoint(string pageUrl,string saved)=>DefaultOnlineEndpointForPage(pageUrl,saved,LocalWebAcceptanceBuild);

        internal static string DefaultOnlineEndpointForPage(string pageUrl,string saved,bool acceptanceBuild)
        {
            // A specifically published temporary game page provides its own room API.
            // Native and permanent web builds retain the canonical room server.
            if(Uri.TryCreate(pageUrl,UriKind.Absolute,out var page)&&string.IsNullOrEmpty(page.UserInfo))
            {
#if ORDER_LOCAL_WEB_ACCEPTANCE || UNITY_EDITOR
                if(acceptanceBuild&&page.Scheme==Uri.UriSchemeHttp&&page.IsLoopback)return page.GetLeftPart(UriPartial.Authority);
#endif
                if(page.Scheme==Uri.UriSchemeHttps&&page.Host.Equals("18780-server-100-oh2iwb2mqcm2.t.gptadmin.bezrabotnyi.com",StringComparison.OrdinalIgnoreCase))
                    return page.GetLeftPart(UriPartial.Authority);
            }
            return string.IsNullOrWhiteSpace(saved)?"https://order.bezrabotnyi.com":saved;
        }

        internal static bool TryDecodeOnlineHand(OnlineRoomState state,bool random,out int[] stock)
        {
            stock=null;
            if(state==null)return false;
            if(!random)return (string.IsNullOrEmpty(state.cardMode)||state.cardMode=="all")&&
                (state.hand==null||state.hand.Length==0);
            if(state.cardMode!="random"||state.hand==null||state.hand.Length!=StartingHandSize)return false;
            var decoded=new int[Enum.GetValues(typeof(CardKind)).Length];
            foreach(string name in state.hand)
            {
                if(!Enum.TryParse<CardKind>(name,out var kind)||kind.ToString()!=name||
                    !Shelf.Contains(kind))return false;
                decoded[(int)kind]++;
            }
            if(decoded[(int)CardKind.CreateCube]+decoded[(int)CardKind.CreateSphere]!=2||
                decoded[(int)CardKind.Push]<1||decoded[(int)CardKind.Pause]<1)return false;
            stock=decoded;return true;
        }

        private void SelectOnlineCardMode(bool random)
        {
            onlineRandomRequested=random;
            directoryRequested=false;directoryRooms=Array.Empty<DirectoryRoom>();directoryScroll=Vector2.zero;
            onlineNotice="";
            SwitchMenuPage(MenuPage.OnlineSetup);
        }

        private void DrawOnlineSetup(Rect panel)
        {
#if UNITY_WEBGL
            onlineEndpointInput??=DefaultOnlineEndpoint(Application.absoluteURL,PlayerPrefs.GetString("Order.Online.Endpoint", ""));
#else
            onlineEndpointInput??=DefaultOnlineEndpoint(null,PlayerPrefs.GetString("Order.Online.Endpoint", ""));
#endif
            if(!directoryRequested&&!onlineBusy)RefreshRoomDirectory();
            Label(new Rect(panel.x+10,panel.y+12,panel.width-20,34),onlineRandomRequested?"Игра по сети · случайные карты":"Игра по сети · все карты",20,Letter,TextAnchor.MiddleCenter,true);
            Label(new Rect(panel.x+14,panel.y+50,panel.width-28,16),"Сервер комнат",12,Muted);
            GUI.SetNextControlName("onlineEndpoint");
            onlineEndpointInput=TextBox(new Rect(panel.x+14,panel.y+70,panel.width-28,30),onlineEndpointInput,200);
            roomPublic=!Switch(new Rect(panel.x+16,panel.y+107,panel.width-32,26),"Закрытая комната, вход только по коду",!roomPublic);
            if(roomPublic)
            {
                GUI.SetNextControlName("roomName");
                roomName=TextBox(new Rect(panel.x+14,panel.y+139,panel.width-28,30),roomName,40);
                if(string.IsNullOrEmpty(roomName))Label(new Rect(panel.x+24,panel.y+141,panel.width-44,26),"Название комнаты, если хочешь",12,Muted);
            }
            if(MenuButton(panel,0,"Создать комнату",174,40,32)&&!onlineBusy)ConnectOnline(false);
            Label(new Rect(panel.x+14,panel.y+215,panel.width-28,20),"Код комнаты друга",12,Muted);
            GUI.SetNextControlName("onlineCode");
            onlineCodeInput=TextBox(new Rect(panel.x+14,panel.y+237,panel.width-28,30),onlineCodeInput,10).ToUpperInvariant();
            if(MenuButton(panel,0,"Подключиться по коду",274,40,32)&&!onlineBusy)ConnectOnline(true);
            Label(new Rect(panel.x+14,panel.y+316,panel.width-130,24),"Открытые комнаты",15,Parchment,TextAnchor.MiddleLeft,true);
            if(Button(new Rect(panel.xMax-112,panel.y+315,98,25),"Обновить",Tile,Parchment,!onlineBusy))RefreshRoomDirectory();
            var viewport=new Rect(panel.x+14,panel.y+345,panel.width-28,132);
            if(!DrawPlate(viewport,Plate.Field,new Color(.050f,.045f,.046f,.9f),Steel))Rounded(viewport,new Color(.045f,.040f,.040f,.85f),3f);
            if(directoryRooms.Length==0) Label(viewport,onlineBusy?"Загрузка…":"Нет открытых комнат",12,Muted,TextAnchor.MiddleCenter);
            else
            {
                var inner=new Rect(0,0,viewport.width-16,Mathf.Max(viewport.height,directoryRooms.Length*37));
                directoryScroll=GUI.BeginScrollView(viewport,directoryScroll,inner);
                for(int i=0;i<directoryRooms.Length;i++)
                {
                    var r=directoryRooms[i];float y=i*37;
                    Label(new Rect(6,y,inner.width-116,32),r.name+"   1/2",12,Parchment);
                    if(Button(new Rect(inner.width-100,y+3,94,29),"Войти",Tile,Parchment,!onlineBusy))
                    {onlineCodeInput=r.code;ConnectOnline(true);}
                }
                GUI.EndScrollView();
            }
            Label(new Rect(panel.x+14,panel.y+483,panel.width-28,24),onlineBusy?"Связь с сервером…":onlineNotice,11,Parchment,TextAnchor.MiddleCenter);
            if(MenuButton(panel,0,"Назад",515,40,32))SwitchMenuPage(MenuPage.OnlineCardSetup);
        }

        private void RefreshRoomDirectory()
        {
            if(onlineBusy||onlineMode)return;
            directoryRequested=true;
            if(!TryOnlineBase(onlineEndpointInput,out var url)){onlineNotice="Нужен HTTPS-адрес сервера";return;}
            onlineBaseUrl=url;
            var query="/v1/rooms?protocol=2&engineVersion="+Uri.EscapeDataString(SandboxPresets.EngineVersion)+"&physicsVersion="+Uri.EscapeDataString(SandboxPresets.PhysicsVersion);
            if(onlineRandomRequested)query+="&cardMode=random";
            StartCoroutine(OnlineRequest("GET",query,null,false,text=>{directoryRooms=ParseRoomDirectory(text);directoryScroll=Vector2.zero;onlineNotice="";}));
        }

        private void ConnectOnline(bool join)
        {
            if(onlineBusy||onlineMode)return;
            if(!TryOnlineBase(onlineEndpointInput,out var url)){onlineNotice="Нужен HTTPS-адрес сервера";return;}
            string code=onlineCodeInput.Trim().ToUpperInvariant();
            if(join&&!OnlineCodeValid(code)){onlineNotice="Код состоит из 10 символов";return;}
            onlineBaseUrl=url;PlayerPrefs.SetString("Order.Online.Endpoint",url);onlineNotice="";
            string path=join?"/v1/rooms/"+code+"/join":"/v1/rooms";
            StartCoroutine(OnlineRequest("POST",path,JsonUtility.ToJson(new OnlineVersion{isPublic=!join&&roomPublic,roomName=!join?roomName:"",cardMode=OnlineRequestedCardMode}),false,
                text=>{
                    var joined=JsonUtility.FromJson<OnlineJoin>(text);
                    if(joined==null||string.IsNullOrEmpty(joined.token)||joined.token.Length!=43||
                        (joined.side!=-1&&joined.side!=1)||joined.state==null||!OnlineCodeValid(joined.state.code)||
                        !TryDecodeOnlineHand(joined.state,onlineRandomRequested,out _))
                    {onlineNotice="Сервер вернул неверный ответ";return;}
                    StartHotseat();
                    ResetOnlineAiInvite();
                    onlineMode=true;onlineLost=false;onlineSide=joined.side;onlineToken=joined.token;
                    onlineFinalStarted=false;onlineResultSent=false;onlineState=null;
                    onlineCodeInput=joined.state.code;onlineNotice="";
                    ApplyOnlineState(joined.state);
                }));
        }

        private IEnumerator OnlineRequest(string verb,string path,string body,bool authenticated,Action<string> success,
            bool roomLossOn404=true,Action<long> failure=null)
        {
            if(onlineBusy)yield break;
            onlineBusy=true;
            int generation=onlineGeneration;
            using(var request=new UnityWebRequest(onlineBaseUrl+path,verb))
            {
                request.downloadHandler=new DownloadHandlerBuffer();
                request.timeout=7;
                if(body!=null)
                {
                    request.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                    request.SetRequestHeader("Content-Type","application/json");
                }
                if(authenticated)request.SetRequestHeader("Authorization","Bearer "+onlineToken);
                yield return request.SendWebRequest();
                if(generation!=onlineGeneration)yield break;
                onlineBusy=false;onlineSubmitting=false;
                onlineNextPoll=Time.realtimeSinceStartupAsDouble+.8;
                if(request.result==UnityWebRequest.Result.Success)
                {
                    try{success(request.downloadHandler.text);}
                    catch(Exception){onlineNotice="Ошибка данных сервера";}
                }
                else
                {
                    onlineNotice=request.responseCode switch{
                        401 or 403=>"Сеанс недействителен",
                        404=>"Комната не найдена",
                        409=>authenticated?"Ход изменился":"Комната полна или другой режим карт",
                        422=>"Карты или версия не приняты",
                        _=>"Нет связи с сервером"};
                    if(authenticated&&(request.responseCode==401||request.responseCode==403||roomLossOn404&&request.responseCode==404))
                    {onlineLost=true;ResetOnlineAiInvite();}
                    failure?.Invoke(request.responseCode);
                    onlineNextPoll=Time.realtimeSinceStartupAsDouble+2;
                }
            }
        }

        private string OnlinePath=>"/v1/rooms/"+onlineState.code;
        private void TickOnline()
        {
            if(!onlineMode||onlineState==null||onlineLost)return;
            if(onlineResultSent&&onlineState.status=="finished"&&(onlineState.resultState=="agreed"||onlineState.resultState=="different"))return;
            double now=Time.realtimeSinceStartupAsDouble;
            float time=(float)Math.Max(0,onlineDeadline-now);
            if(onlineState.status=="planning")
                localTurn=new LocalTurn(OnlineLocalSide,1,time);
            if(onlineBusy||now<onlineNextPoll)return;
            if(OnlineOwnTurn&&time<=2f){SubmitOnlineTurn();return;}
            if(onlineState.status=="finished"&&reveal&&!onlineResultSent&&!string.IsNullOrEmpty(onlineState.transcriptHash))
            {
                var request=new OnlineResult{transcriptHash=onlineState.transcriptHash,verdict=verdict==RoundVerdict.Pending?"Draw":verdict.ToString()};
                StartCoroutine(OnlineRequest("POST",OnlinePath+"/result",JsonUtility.ToJson(request),true,
                    text=>{ApplyOnlineState(JsonUtility.FromJson<OnlineRoomState>(text));onlineResultSent=true;}));
                return;
            }
            StartCoroutine(OnlineRequest("GET",OnlinePath,null,true,
                text=>ApplyOnlineState(JsonUtility.FromJson<OnlineRoomState>(text))));
        }

        private void SubmitOnlineTurn()
        {
            if(!OnlineOwnTurn||onlineBusy)return;
            var own=Lanes().Where(l=>l.Side==onlineSide).ToArray();
            var scenario=SandboxPresets.Encode(new SandboxPresets.Scenario("Online",own,0));
            if(!CanUseScenarioCards(OnlineLocalSide,own))
            {onlineNotice="Нет таких карт в руке";return;}
            if(Encoding.UTF8.GetByteCount(scenario)>120000||!TryOnlineSide(scenario,onlineSide,out _))
            {onlineNotice="Слишком большая или неверная цепочка";onlineNextPoll=Time.realtimeSinceStartupAsDouble+1;return;}
            ReleasePushPlanningForSubmission();
            onlineSubmitting=true;
            var request=new OnlineTurn{revision=onlineState.revision,scenario=scenario};
            StartCoroutine(OnlineRequest("POST",OnlinePath+"/turn",JsonUtility.ToJson(request),true,
                text=>ApplyOnlineState(JsonUtility.FromJson<OnlineRoomState>(text))));
        }

        private void ApplyOnlineState(OnlineRoomState next)
        {
            if(next==null||!OnlineCodeValid(next.code)||next.revision<1||
                (next.status!="waiting"&&next.status!="planning"&&next.status!="finished")||
                next.activeSide!=0||
                next.status=="planning"&&(!string.IsNullOrEmpty(next.blue)||!string.IsNullOrEmpty(next.amber))||
                onlineState!=null&&(onlineState.code!=next.code||next.revision<onlineState.revision))
            {onlineNotice="Неверное состояние комнаты";return;}
            Lane[] blue=null,amber=null;
            if(!string.IsNullOrEmpty(next.blue)&&!TryOnlineSide(next.blue,-1,out blue)||
                !string.IsNullOrEmpty(next.amber)&&!TryOnlineSide(next.amber,1,out amber)||
                next.status=="finished"&&(blue==null||amber==null||!next.blueReady||!next.amberReady||string.IsNullOrEmpty(next.transcriptHash)))
            {onlineNotice="Несовместимые заклинания";onlineLost=true;ResetOnlineAiInvite();return;}
            // The server hands us only our authenticated inventory. Freeze that
            // stock for this simultaneous round; reject a changing/unknown hand.
            if(!TryDecodeOnlineHand(next,onlineRandomRequested,out var ownStock)||
                onlineState!=null&&onlineRandomRequested&&
                (dealtHands==null||dealtHands[OnlineLocalSide]==null||
                 !dealtHands[OnlineLocalSide].SequenceEqual(ownStock)))
            {onlineNotice="Неверный режим или рука комнаты";onlineLost=true;ResetOnlineAiInvite();return;}
            if(onlineState==null&&onlineRandomRequested)
            {
                randomHandMode=true;handRandom=null;
                dealtHands=new int[2][];dealtHands[OnlineLocalSide]=ownStock;
            }
            var previousStatus=onlineState?.status;
            bool changed=onlineState==null||next.revision!=onlineState.revision;
            onlineState=next;onlineNotice="";
            if(next.status!="waiting")ResetOnlineAiInvite();
            onlineDeadline=Time.realtimeSinceStartupAsDouble+
                Math.Max(0,Math.Min(60,(next.deadlineUnixMs-next.serverTimeUnixMs)/1000.0));
            localTurn=new LocalTurn(OnlineLocalSide,1,(float)Math.Max(0,onlineDeadline-Time.realtimeSinceStartupAsDouble));
            // A peer's ready flag is not a new turn. Preserve the player's
            // current cards, selection and undo history until both are committed.
            if(!changed)return;
            if(previousStatus=="planning"&&next.status=="planning"){CaptureMatchArchiveOnline();return;}
            var local=Lanes();
            var merged=(blue??local.Where(l=>l.Side==-1).ToArray()).Concat(amber??local.Where(l=>l.Side==1).ToArray()).ToArray();
            loadingPreset=true;
            try{ApplySavedRows(merged);Refresh();PreservePreviewTick(0);UpdateReplayFrame();}
            finally{loadingPreset=false;}
            SelectLane(sideLanes[onlineSide<0?0:1][0]);editHistory.Reset(Lanes());
            CaptureMatchArchiveOnline();
            if(next.status=="planning")AnnounceLocalTurn();
            if(next.status=="finished"&&!onlineFinalStarted&&shadow!=null)
            {onlineFinalStarted=true;cast=shadow;StartReplay();}
        }

        internal bool VerifyOnlineCardReveal(int side)
        {
            StartHotseat();
            onlineMode=true;onlineSide=side;onlineFinalStarted=false;onlineState=null;
            string code="ABC123DEF0";
            var blue=new Lane(-1,0,new[]{new Card(CardKind.CreateCube),new Card(CardKind.Push,Modifier.AimAtVial)});
            var amber=new Lane(1,0,new[]{new Card(CardKind.CreateSphere),new Card(CardKind.Grow)});
            string Packet(Lane row)=>SandboxPresets.Encode(new SandboxPresets.Scenario("Online",new[]{row},0));
            try
            {
                ApplyOnlineState(new OnlineRoomState{code=code,status="planning",revision=2,deadlineUnixMs=60000});
                var mine=side<0?blue:amber;
                var own=sideLanes[side<0?0:1][0];
                foreach(var c in mine.Whites)if(!InsertAt(own,cards[own].Count,c))return false;
                ApplyOnlineState(new OnlineRoomState{code=code,status="planning",revision=3,blueReady=true,deadlineUnixMs=60000});
                if(cards[own].Count!=mine.Whites.Count||cards[sideLanes[side<0?1:0][0]].Count!=0)return false;
                var final=new OnlineRoomState{code=code,status="finished",revision=4,blueReady=true,amberReady=true,
                    blue=Packet(blue),amber=Packet(amber),transcriptHash="test-transcript"};
                ApplyOnlineState(final);
                // Both read-only rows are still the actual cards consumed by DrawFlatCardView.
                return onlineFinalStarted&&cast!=null&&Lanes().Any(r=>r.Side==-1&&r.Whites.SequenceEqual(blue.Whites))&&
                    Lanes().Any(r=>r.Side==1&&r.Whites.SequenceEqual(amber.Whites))&&!CanEditLane(sideLanes[0][0])&&!CanEditLane(sideLanes[1][0]);
            }
            finally{ReturnToSandbox();}
        }

        private string OnlineTurnLabel()
        {
            if(onlineLost)return "Связь потеряна";
            if(onlineState?.status=="waiting")return "КОД "+onlineState.code;
            if(onlineState?.status=="finished")
            {
                if(onlineState.resultState=="different")return "Расчёты разошлись";
                if(!reveal)return "Идёт розыгрыш";
                return verdict==RoundVerdict.LeftWins?"Победа синих":verdict==RoundVerdict.RightWins?"Победа янтарных":"Ничья";
            }
            int sec=Mathf.Clamp(Mathf.CeilToInt(localTurn.Remaining),0,60);
            var label=SideCommitted(onlineState,onlineSide)?"Твои ряды отправлены":OnlineOpponentReady?"Соперник готов":"Твой ход";
            return $"{label} · {sec/60:00}:{sec%60:00}";
        }
        private string OnlineActionLabel()=>onlineLost?"Нет связи":onlineState?.status=="waiting"?"Копировать код":
            onlineState?.status=="finished"?"В песочницу":OnlineOwnTurn?"Подтвердить ход":"Ждём соперника";
        private bool OnlineActionEnabled=>!onlineLost&&(onlineState?.status=="waiting"||onlineState?.status=="finished"||OnlineOwnTurn&&!onlineBusy);
#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void OrderCopyRoomCode(string code);
#endif
        private void CopyOnlineRoomCode()
        {
            if(onlineState?.status!="waiting"||!OnlineCodeValid(onlineState.code))return;
#if UNITY_WEBGL && !UNITY_EDITOR
            OrderCopyRoomCode(onlineState.code);
#else
            GUIUtility.systemCopyBuffer=onlineState.code;
#endif
        }
        private void OnlineAction()
        {
            if(onlineState?.status=="waiting")CopyOnlineRoomCode();
            else if(onlineState?.status=="finished")ReturnToSandbox();
            else SubmitOnlineTurn();
        }
        private void StopOnlineSession()
        {
            ++onlineGeneration;
            onlineMode=onlineBusy=onlineSubmitting=onlineLost=onlineResultSent=onlineFinalStarted=false;
            onlineState=null;onlineToken=null;onlineNotice="";ResetOnlineAiInvite();
            onlineRandomRequested=false;
            directoryRequested=false;directoryRooms=Array.Empty<DirectoryRoom>();directoryScroll=Vector2.zero;
        }
    }
}
