#!/usr/bin/env bash
# Restores every project and fails when a direct or transitive package has a known vulnerability.
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

status=0
while IFS= read -r project; do
    printf 'Auditing %s\n' "$project"
    # NU1901-NU1904 are advisories by severity. NU1900 and NU1905 mean the data could not be read.
    dotnet restore "$project" --verbosity quiet -p:NuGetAudit=true -p:NuGetAuditLevel=low -p:NuGetAuditMode=all \
        -warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905 || status=1
done < <(git ls-files '*.csproj')

if ((status != 0)); then printf 'A package audit failed. See the errors above.\n' >&2; fi
exit "$status"
