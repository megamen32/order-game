"""Source wiring checks complement the executable C# contract and JS tests.

A Unity render/browser test remains required before publishing the UI.
"""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1] / 'Assets' / 'SpellDuel'

class OnlineAiInviteWiringTests(unittest.TestCase):
    def setUp(self):
        self.ui = (ROOT / 'OnlineAiGuest.cs').read_text()
        self.network = (ROOT / 'OnlineMultiplayer.cs').read_text()

    def test_waiting_host_opt_in_and_revoke(self):
        self.assertIn('OnlineAiGrantContract.CanInvite(onlineState?.status,onlineSide,onlineState?.code)', self.ui)
        self.assertIn('if(Button(action,"Разрешить одному ИИ занять место"', self.ui)
        self.assertIn('OnlinePath+"/mcp-grant",JsonUtility.ToJson(request),true', self.ui)
        self.assertIn('OnlinePath+"/mcp-grant-revoke",null,true', self.ui)
        self.assertIn('if(authenticated)request.SetRequestHeader("Authorization","Bearer "+onlineToken)', self.network)
        self.assertIn('roomLossOn404:false', self.ui)

    def test_clipboard_only_typed_unexpired_grant(self):
        copy = self.ui.split('private void CopyOnlineAiGrant()', 1)[1]
        self.assertIn('if(!OnlineAiGrantActive)return;', copy)
        self.assertIn('OrderCopyAiGrant(onlineAiGrantShare)', copy)
        self.assertNotIn('onlineToken', copy)
        self.assertNotIn('PlayerPrefs', self.ui)
        self.assertIn('OnlineAiGrantContract.TryShare(reply,room,out var share,out var seconds)', self.ui)
        self.assertIn('onlineAiGrantShare=share;', self.ui)
        self.assertIn('if(!string.IsNullOrEmpty(onlineAiGrantShare)&&!OnlineAiGrantActive)', self.ui)
        self.assertIn('if(next.status!="waiting")ResetOnlineAiInvite();', self.network)
        self.assertIn('onlineState=null;onlineToken=null;onlineNotice="";ResetOnlineAiInvite();', self.network)

    def test_browser_native_challenge_prompt_does_not_issue_grant(self):
        self.assertIn('"Код MCP-сессии (Ctrl+V / Cmd+V)"', self.ui)
        self.assertIn('"Ввести код",shade,Blue,!onlineBusy))', self.ui)
        self.assertIn('PromptOnlineAiChallenge();', self.ui)
        prompt = self.ui.split('private void PromptOnlineAiChallenge()',1)[1].split('#endif',1)[0]
        self.assertIn('OrderPromptAiChallenge(onlineAiChallenge)', prompt)
        self.assertIn('TryApplyChallenge(candidate,ref onlineAiChallenge)', prompt)
        self.assertNotIn('onlineToken',prompt)
        self.assertNotIn('OnlineRequest',prompt)
        self.assertNotIn('IssueOnlineAiGrant',prompt)

    def test_waiting_panel_blocks_camera_controls(self):
        self.assertIn('float noticeY=DrawOnlineAiInvite(width);', (ROOT/'Hotseat.cs').read_text())
        self.assertIn('OverOnlineAiInvite(point,width)||OverFlatControl', (ROOT/'CardPanelLayout.cs').read_text())
        self.assertIn('!onlineAiInviteOpen&&!functionTextFocused', (ROOT/'ArenaCamera.cs').read_text())
        self.assertIn('if(onlineAiInviteOpen&&!MenuIsOpen)', (ROOT/'PauseMenu.cs').read_text())

if __name__ == '__main__': unittest.main()
