#!/bin/bash
# Swaps an uploaded build of the dashboard into place. deploy.ps1 fills in @SERVICE@, @DIR@ and @EXE@ and runs this
# under systemd-run, so it finishes even if the SSH connection that started it drops. If the new build doesn't stay
# running, the previous build and unit come back.
set -u

service='@SERVICE@'
dir='@DIR@'
exe='@EXE@'
unit="/etc/systemd/system/$service.service"

log() { echo "deploy: $*"; }

rollback() {
    log "failed: $1; restoring the previous build"
    systemctl stop "$service"
    if [ -d "$dir.old" ]; then
        rm -rf "$dir.failed"
        [ -d "$dir" ] && mv "$dir" "$dir.failed"
        mv "$dir.old" "$dir"
    fi
    if [ -f "$unit.old" ]; then
        mv -f "$unit.old" "$unit"
    fi
    systemctl daemon-reload
    # On a first deploy there is nothing to go back to; leave the failed build stopped
    if [ -d "$dir" ] && [ -f "$unit" ] && [ -d "$dir.failed" ]; then
        systemctl start "$service"
    fi
    exit 1
}

[ -d "$dir.new" ] || { log "no uploaded build at $dir.new"; exit 1; }
[ -f "/tmp/$service.service" ] || { log "no uploaded unit at /tmp/$service.service"; exit 1; }

rm -rf "$dir.old"
rm -f "$unit.old"
[ -f "$unit" ] && cp -p "$unit" "$unit.old"

# The dashboard is only a window onto the other systems, so this gap affects nothing but the screen.
log "stopping $service"
systemctl stop "$service" 2>/dev/null
[ -d "$dir" ] && mv "$dir" "$dir.old"
mv "$dir.new" "$dir" || rollback "moving the new build into place"
chmod +x "$dir/$exe" || rollback "marking the new build executable"
install -o root -g root -m 0644 "/tmp/$service.service" "$unit" || rollback "installing the unit"
systemctl daemon-reload || rollback "reloading systemd"
systemctl enable "$service" || rollback "enabling the service"
systemctl start "$service" || rollback "starting the service"
log "started $service"

# Starting only says it launched; a build that dies at startup restarts every 10 s, so check it stays up
sleep 5
pid=$(systemctl show -p MainPID --value "$service")
sleep 20
if [ "$(systemctl is-active "$service")" != active ] || [ "$pid" = 0 ] || [ "$(systemctl show -p MainPID --value "$service")" != "$pid" ]; then
    rollback "the service didn't stay running"
fi

rm -rf "$dir.failed"
log "running as PID $pid"
