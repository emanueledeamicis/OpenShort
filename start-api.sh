#!/bin/sh
# Starts the API as the user "app" of the .NET image instead of root. Run by supervisord, as root.
#
# The data folder belongs to root in the volumes of the versions that ran everything as root, and in a
# folder of the host mounted there: it is given to "app" at every start, before the API opens the database.
data=/app/data

run_as_app() {
    setpriv --reuid=app --regid=app --init-groups --inh-caps=-all "$@"
}

mkdir -p "$data"
# -h: a link is changed itself, never the file it points to
find "$data" ! -user app -exec chown -h app:app {} + 2>/dev/null

# Prints what "app" cannot write. It fails when "app" cannot read a folder, or the user cannot be changed.
if blocked=$(run_as_app find "$data" ! -type l ! -writable -print 2>/dev/null) && [ -z "$blocked" ]; then
    export HOME=/home/app
    exec setpriv --reuid=app --regid=app --init-groups --inh-caps=-all dotnet OpenShort.Api.dll
fi

# Some network folders refuse to change the owner, and some containers run without that permission: OpenShort
# worked there before, and keeps working
echo "warn: The API runs as $(id -un 2>/dev/null || id -u) and not as app: $data cannot be given to the user app (uid $(id -u app))." >&2
exec dotnet OpenShort.Api.dll
