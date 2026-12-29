#!/usr/bin/env python3
"""Exercise the local MCP protocol using only a temporary game exchange fixture."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

SCRIPT = Path(__file__).with_name("order_mcp.py")

class LocalProtocolTest(unittest.TestCase):
    def test_default_editor_follows_project_and_explicit_override_wins(self):
        import io
        from unittest.mock import patch
        import order_mcp
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "ProjectSettings").mkdir()
            version = root / "ProjectSettings/ProjectVersion.txt"
            version.write_text("m_EditorVersion: 7000.0.0b2\nm_EditorVersionWithRevision: 7000.0.0b2 (abc)\n")
            def chosen(*extra):
                with (patch.object(order_mcp, "ROOT", root),
                      patch.object(sys, "argv", [str(SCRIPT), "--call", "get_turn", *extra]),
                      patch.object(sys, "stdin", io.StringIO("{}")),
                      patch.object(sys, "stdout", io.StringIO()),
                      patch.object(order_mcp, "dispatch_tool", return_value={}) as dispatch):
                    self.assertEqual(order_mcp.main(), 0)
                    return dispatch.call_args.args[-1]
            self.assertEqual(chosen(), Path("/Applications/Unity/Hub/Editor/7000.0.0b2/Unity.app/Contents/MacOS/Unity").resolve())
            version.write_text("m_EditorVersion: 7001.2.3f1\n")
            self.assertEqual(chosen(), Path("/Applications/Unity/Hub/Editor/7001.2.3f1/Unity.app/Contents/MacOS/Unity").resolve())
            version.unlink()
            override = root / "custom-unity"
            self.assertEqual(chosen("--unity", str(override)), override.resolve())

    def test_named_functions_validate_expansion(self):
        from order_mcp import validate_rows
        def rule(kind,lo=1,hi=1):
            return {"kind":kind,"modifiers":["None"],"strengthMin":lo,"strengthMax":hi,
                    "offsetMin":[-10,0,-10],"offsetMax":[10,3,10]}
        request={"status":"waiting","turnId":"f","activeSide":1,"maxRows":8,"maxCardsPerRow":32,"maxCards":128,
                 "allowedCards":[rule("Function"),rule("CreateCube"),rule("Pause",1/120,5),rule("Push",0,2)]}
        def leaf(kind,strength=1,ticks=0,**kw):
            return dict(kind=kind,modifier="None",parameters=[0,0,0,strength],pauseTicks=ticks,**kw)
        pause=leaf("Pause",.25,30,parent=1)
        inner=leaf("Function",1,60,parent=-1,functionName="Пауза",repeat=2)
        # Parent indices are preorder. Index 1 is a nested function.
        inner["parent"]=-1
        nested=leaf("Function",1,120,functionName="Внешняя",repeat=2,
                    functionNodes=[inner,dict(pause,parent=0)])
        rows=[{"identity":[1,0],"cards":[leaf("CreateCube"),nested]}]
        self.assertEqual(validate_rows(request,"f",rows)["rows"],rows)
        repeated_creator=leaf("Function",1,0,functionName="Нельзя",repeat=2,
                              functionNodes=[leaf("CreateCube",parent=-1)])
        with self.assertRaises(ValueError):
            validate_rows(request,"f",[{"identity":[1,0],"cards":[repeated_creator]}])
        broken=dict(nested,functionNodes=[dict(inner,parent=0),dict(pause,parent=0)])
        with self.assertRaises(ValueError):
            validate_rows(request,"f",[{"identity":[1,0],"cards":[broken]}])
        self.assertRaises(ValueError,validate_rows,request,"f",
                          [{"identity":[1,0],"cards":[dict(nested,pauseTicks=1)]}])

    def test_creator_orientation(self):
        from order_mcp import validate_rows
        request={"status":"waiting","turnId":"rotation","activeSide":1,"allowedCards":[
            {"kind":"CreateCube","modifiers":["None"],"strengthMin":1,"strengthMax":1,
             "offsetMin":[-10,0,-10],"offsetMax":[10,3,10],"spawnEulerLimit":180},
            {"kind":"Push","modifiers":["None"],"strengthMin":0,"strengthMax":2,
             "offsetMin":[-3,-3,-3],"offsetMax":[3,3,3]}]}
        creator={"kind":"CreateCube","modifier":"None","parameters":[0,0,0,1],"pauseTicks":0,"spawnEuler":[20,-45,180]}
        rows=[{"identity":[1,0],"cards":[creator]}]
        self.assertEqual(validate_rows(request,"rotation",rows)["rows"],rows)
        for card in (dict(creator,spawnEuler=[181,0,0]),dict(creator,spawnEuler=[0,0]),dict(creator,kind="Push")):
            with self.assertRaises(ValueError):
                validate_rows(request,"rotation",[{"identity":[1,0],"cards":[card]}])

    def test_stdio(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            visible = {"version": 1, "title": "Fixture", "tick": 0, "rows": [
                {"identity": [-1, 0], "cards": []}, {"identity": [1, 0], "cards": []}]}
            request = {
                "version": 1, "status": "waiting", "turnId": "fixture-turn", "turnNumber": 2,
                "activeSide": 1, "remainingSeconds": 60, "maxRows": 8, "maxCardsPerRow": 32, "maxCards": 128,
                "scenarioJson": json.dumps(visible), "allowedCards": [
                    {"kind": "CreateCube", "modifiers": ["None"], "strengthMin": 1, "strengthMax": 1,
                     "offsetMin": [-10, 0, -10], "offsetMax": [10, 3, 10]},
                    {"kind": "Push", "modifiers": ["None","AimAtVial"], "strengthMin": 0, "strengthMax": 2,
                     "offsetMin": [-3,-3,-3], "offsetMax": [3,3,3], "directionLimit": 10}
                ]}
            (folder / "request.json").write_text(json.dumps(request))
            (folder / "last-session.json").write_text(json.dumps(visible))
            card = {"kind": "CreateCube", "modifier": "None", "parameters": [0,0,0,1], "pauseTicks": 0}
            push = {"kind": "Push", "modifier": "None", "parameters": [0,0,0,.4],
                    "pauseTicks": 0, "direction": [0,1,-2]}
            rows = [{"identity": [1,0], "cards": [card,push]}]
            def call(i, name, args):
                return {"jsonrpc":"2.0","id":i,"method":"tools/call","params":{"name":name,"arguments":args}}
            messages = [
                {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26"}},
                {"jsonrpc":"2.0","method":"notifications/initialized"},
                {"jsonrpc":"2.0","id":2,"method":"tools/list"},
                call(3,"get_turn",{}),
                call(4,"submit_turn",{"turn_id":"stale","rows":rows}),
                call(5,"submit_turn",{"turn_id":"fixture-turn","rows":[{"identity":[-1,0],"cards":[card]}]}),
                call(6,"submit_turn",{"turn_id":"fixture-turn","rows":[{"identity":[1,0],"cards":[dict(card,parameters=[-10,0,0,1])]}]}),
                call(7,"submit_turn",{"turn_id":"fixture-turn","rows":rows}),
                call(8,"submit_turn",{"turn_id":"fixture-turn","rows":rows}),
                call(9,"get_current_sandbox",{}),
                call(10,"simulate_current",{"snapshot_id":"stale"}),
            ]
            result = subprocess.run([sys.executable,str(SCRIPT),"--exchange-dir",tmp],
                input="\n".join(map(json.dumps,messages))+"\n",text=True,capture_output=True,check=True)
            replies={r["id"]:r["result"] for r in map(json.loads,result.stdout.splitlines())}
            self.assertEqual(replies[1]["serverInfo"]["name"],"order-local")
            self.assertEqual({t["name"] for t in replies[2]["tools"]},{"get_turn","simulate_candidate","submit_turn","get_current_sandbox","simulate_current"})
            self.assertEqual(json.loads(replies[3]["content"][0]["text"])["scenario"],visible)
            self.assertEqual(json.loads(replies[9]["content"][0]["text"])["scenario"],visible)
            for i in [4,5,6,8,10]:
                self.assertTrue(replies[i]["isError"])
            self.assertTrue(json.loads(replies[7]["content"][0]["text"])["submitted"])
            response=json.loads((folder/"response.json").read_text())
            self.assertEqual(json.loads(response["ownScenarioJson"])["rows"],rows)
            self.assertEqual(json.loads((folder/"request.json").read_text()),request)

if __name__=="__main__":
    unittest.main()
