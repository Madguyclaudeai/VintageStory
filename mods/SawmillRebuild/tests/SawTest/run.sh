#!/bin/bash
# Builds the mod and this test and runs them on the real game server.
# VINTAGE_STORY = an unpacked 1.23.0-pre.5 server. SRV = folder with srv.py and conf.json (project files, tools/cloud-server/tests-1.23).
set -e
export VINTAGE_STORY="${VINTAGE_STORY:-/tmp/vs/game}" SRV="${SRV:-/mnt/project-files/tools/cloud-server/tests-1.23}"
cd "$(dirname "$0")"
(cd ../.. && dotnet build -c Release -v q --nologo)
dotnet build -c Release -v q --nologo
mkdir -p /tmp/w && python3 -c "
import json,sys; c=json.load(open(sys.argv[1])); c['PassTimeWhenEmpty']=True; json.dump(c,open('/tmp/w/conf.json','w'))" "$SRV/conf.json"
python3 "$SRV/srv.py" saw 42555 "$VINTAGE_STORY" SawmillRebuild -x "$PWD" -- /sawtest "~${WAIT:-36}"
grep -h 'sawtest\]' /tmp/srv/saw/Logs/server-main.log | sed 's/.*\[sawtest\] //'
echo '--- log lines about the mod, warnings and errors'
grep -hiE 'sawmillrebuild|\[(Warning|Error|Fatal)\]|exception' /tmp/srv/saw/Logs/server-main.log | sort | uniq -c | sort -rn | head -30
