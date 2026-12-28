using System;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private bool onlineAiInviteOpen;
        private string onlineAiChallenge="",onlineAiGrantShare="",onlineAiNotice="";
        private double onlineAiGrantDeadline;
        private bool OnlineAiCanInvite=>onlineMode&&!onlineLost&&!randomHandMode&&!onlineRandomRequested&&OnlineAiGrantContract.ProofValid(onlineToken)&&
            OnlineAiGrantContract.CanInvite(onlineState?.status,onlineSide,onlineState?.code);
        private bool OnlineAiGrantActive=>OnlineAiCanInvite&&OnlineAiGrantContract.ShareValid(onlineAiGrantShare)&&
            Time.realtimeSinceStartupAsDouble<onlineAiGrantDeadline;

        private static Rect OnlineAiInviteToggle(float width)=>new Rect(width*.5f-112,68,224,29);
        private static Rect OnlineAiInvitePanel(float width)
        {
            float w=Mathf.Min(440,width-24);
            return new Rect((width-w)*.5f,68,w,155);
        }
        private bool OverOnlineAiInvite(Vector2 point,float width)=>OnlineAiCanInvite&&
            (onlineAiInviteOpen?OnlineAiInvitePanel(width):OnlineAiInviteToggle(width)).Contains(point);

        private void ResetOnlineAiInvite()
        {
            onlineAiInviteOpen=false;onlineAiChallenge="";onlineAiGrantShare="";onlineAiNotice="";onlineAiGrantDeadline=0;
        }
        private void ClearOnlineAiGrant()
        {
            onlineAiGrantShare="";onlineAiGrantDeadline=0;
        }

        private float DrawOnlineAiInvite(float width)
        {
            if(!OnlineAiCanInvite)return 65;
            if(!string.IsNullOrEmpty(onlineAiGrantShare)&&!OnlineAiGrantActive)
            {ClearOnlineAiGrant();onlineAiNotice="Разрешение истекло";}
            var shade=new Color(.10f,.075f,.052f,.97f);
            if(!onlineAiInviteOpen)
            {
                var toggle=OnlineAiInviteToggle(width);
                if(Button(toggle,OnlineAiGrantActive?"Разрешение ИИ выдано":"Пригласить ИИ",shade,Gold,true))
                    onlineAiInviteOpen=true;
                return toggle.yMax+3;
            }
            var panel=OnlineAiInvitePanel(width);
            Panel(panel,shade,Gold);
            Label(new Rect(panel.x+10,panel.y+5,panel.width-60,23),"ИИ-СОПЕРНИК",14,Parchment,TextAnchor.MiddleLeft,true);
            if(Button(new Rect(panel.xMax-42,panel.y+5,32,23),"X",shade,Muted,true))
            {onlineAiInviteOpen=false;GUI.FocusControl("");return panel.yMax+3;}
            if(OnlineAiGrantActive)
            {
                int seconds=Mathf.CeilToInt((float)Math.Max(0,onlineAiGrantDeadline-Time.realtimeSinceStartupAsDouble));
                Label(new Rect(panel.x+12,panel.y+31,panel.width-24,22),$"Разрешено одно место · {seconds} с",13,Parchment,TextAnchor.MiddleCenter,true);
                Label(new Rect(panel.x+12,panel.y+54,panel.width-24,22),"Передайте разрешение только выбранному ИИ",11,Muted,TextAnchor.MiddleCenter);
                float buttonWidth=(panel.width-30)*.5f;
                if(Button(new Rect(panel.x+10,panel.y+83,buttonWidth,32),"Копировать разрешение",shade,Blue,true))
                    CopyOnlineAiGrant();
                if(Button(new Rect(panel.x+20+buttonWidth,panel.y+83,buttonWidth,32),"Отозвать",shade,Gold,!onlineBusy))
                    RevokeOnlineAiGrant();
            }
            else
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                Label(new Rect(panel.x+10,panel.y+31,panel.width-108,19),"Код MCP-сессии (Ctrl+V / Cmd+V)",12,Muted);
                if(Button(new Rect(panel.xMax-95,panel.y+28,85,22),"Ввести код",shade,Blue,!onlineBusy))
                    PromptOnlineAiChallenge();
#else
                Label(new Rect(panel.x+10,panel.y+31,panel.width-20,19),"Код MCP-сессии от выбранного ИИ",12,Muted);
#endif
                GUI.SetNextControlName("onlineAiChallenge");
                bool enabled=GUI.enabled;GUI.enabled=enabled&&!onlineBusy;
                onlineAiChallenge=GUI.TextField(new Rect(panel.x+10,panel.y+52,panel.width-20,27),onlineAiChallenge,OnlineAiGrantContract.ProofLength);
                GUI.enabled=enabled;
                var action=new Rect(panel.x+10,panel.y+83,panel.width-20,32);
                if(Button(action,"Разрешить одному ИИ занять место",shade,Gold,!onlineBusy&&OnlineAiGrantContract.ProofValid(onlineAiChallenge)))
                    IssueOnlineAiGrant();
            }
            Label(new Rect(panel.x+10,panel.y+119,panel.width-20,27),
                onlineBusy?"Связь с сервером…":onlineAiNotice,11,Parchment,TextAnchor.MiddleCenter);
            return panel.yMax+3;
        }

        private void IssueOnlineAiGrant()
        {
            if(!OnlineAiCanInvite||onlineBusy||OnlineAiGrantActive||
                !OnlineAiGrantContract.TryIssue(onlineAiChallenge,out var request))return;
            string room=onlineState.code;
            onlineAiNotice="";
            // Only this explicit local UI action requests a grant; the existing
            // authenticated room request keeps the host bearer in its header.
            StartCoroutine(OnlineRequest("POST",OnlinePath+"/mcp-grant",JsonUtility.ToJson(request),true,
                text=>{
                    if(!OnlineAiCanInvite||onlineState.code!=room)return;
                    var reply=JsonUtility.FromJson<OnlineAiGrantReply>(text);
                    if(!OnlineAiGrantContract.TryShare(reply,room,out var share,out var seconds))
                    {onlineAiNotice="Неверное разрешение сервера";return;}
                    onlineAiGrantShare=share;onlineAiGrantDeadline=Time.realtimeSinceStartupAsDouble+seconds;
                    onlineAiChallenge="";onlineAiNotice="Разрешение одноразовое";
                },roomLossOn404:false,failure:code=>onlineAiNotice=OnlineAiFailure(code)));
        }

        private void RevokeOnlineAiGrant()
        {
            if(!OnlineAiGrantActive||onlineBusy)return;
            string room=onlineState.code;
            StartCoroutine(OnlineRequest("POST",OnlinePath+"/mcp-grant-revoke",null,true,
                text=>{
                    if(!OnlineAiCanInvite||onlineState.code!=room)return;
                    var reply=JsonUtility.FromJson<OnlineAiGrantRevokeReply>(text);
                    if(reply?.revoked!=true){onlineAiNotice="Отзыв не подтверждён";return;}
                    ClearOnlineAiGrant();onlineAiNotice="Разрешение отозвано";
                },roomLossOn404:false,failure:_=>onlineAiNotice="Отзыв не подтверждён. Можно повторить"));
        }

        private static string OnlineAiFailure(long code)=>code switch
        {
            404=>"Сервер пока не поддерживает приглашения ИИ",
            409=>"Место уже занято",
            422=>"Код MCP-сессии не принят",
            _=>"Разрешение не подтверждено сервером"
        };

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void OrderCopyAiGrant(string share);
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern string OrderPromptAiChallenge(string current);

        private void PromptOnlineAiChallenge()
        {
            if(!OnlineAiCanInvite||onlineBusy||OnlineAiGrantActive)return;
            // Native browser text input is opened only by an explicit click.
            // It does not read clipboard automatically or issue any grant.
            var candidate=OrderPromptAiChallenge(onlineAiChallenge);
            if(OnlineAiGrantContract.TryApplyChallenge(candidate,ref onlineAiChallenge))
                onlineAiNotice="Код принят. Подтвердите приглашение";
            else onlineAiNotice="Код не изменён";
            GUI.FocusControl("");
        }
#endif
        private void CopyOnlineAiGrant()
        {
            // Only a valid, unexpired server grant from the waiting room is
            // sent by a deliberate copy button. The host bearer never enters it.
            if(!OnlineAiGrantActive)return;
#if UNITY_WEBGL && !UNITY_EDITOR
            OrderCopyAiGrant(onlineAiGrantShare);
#else
            GUIUtility.systemCopyBuffer=onlineAiGrantShare;
#endif
        }
    }
}
