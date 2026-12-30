# Hangfire distribution and replacement kit

ADR-0047 selects unmodified shared assemblies. These files ship with the ordinary
framework-dependent publish output under `third-party/hangfire/`. Keep the kit
beside redistributed binaries and in container images. No static linking,
single-file bundle, trimming or NativeAOT is qualified by this packet.

| Package | Pin | Corresponding source |
|---|---|---|
| Hangfire.Core / Hangfire.NetCore | 1.8.25 | `core/corresponding-source.tar.gz`, upstream commit `1d4778c23410b365b5f9ce35458202efe0b0f3ea` |
| Hangfire.PostgreSql | 1.21.1 | `postgres/corresponding-source.tar.gz`, upstream commit `e0a4001c6627695d61a0eea19d4403882e4cea34` |
| Cronos (internally merged into Hangfire.Core) | 0.11.1 | `cronos/corresponding-source.tar.gz`, upstream tag `v0.11.1`, commit `b2050abdf910bf5c3b7262d1a09d2c04c0f56f58`; MIT notice at `cronos/LICENSE` |
| Newtonsoft.Json | 13.0.4 | MIT; direct pin supersedes the Core dependency floor |

The kit retains the upstream licence files and notices. `core/COPYING`
contains the GPL and `core/COPYING.LESSER` contains the LGPL. PostgreSql
ships the same LGPL text in both files.

The dependency notices include the [Npgsql licence](dependency-notices/Npgsql-10.0.0-LICENSE.txt)
from the package source commit `a18021849f244716d3b68eefd705677f131f9ace`
and the [Microsoft.Extensions notice](dependency-notices/Microsoft.Extensions-LICENSE.txt)
for the pinned `Microsoft.Extensions.Hosting` 10.0.12 with the NuGet copyright and .NET MIT terms. The development experiments
under `qualification/` stay in the repository.

The archives are complete
`git archive` exports of those exact source commits, including their build/project
files. The provider's install v3–v23 resources are byte-for-byte copies;
`script-sha256.json` pins their original bytes. Only migration execution substitutes
`public` and performs the stock installer's version bookkeeping. Provider code is
unmodified. The LearnStack guard triggers are separate integration code.

The pinned Core build internally merges Cronos 0.11.1 into its netstandard2.0
assembly. It therefore does not appear as a separate dependency in the application's
NuGet graph. The kit records this embedded dependency separately and includes its
complete source archive and original MIT copyright/permission notice. Its source
tag resolves to the commit above. The verifier checks each archive's recorded
git-archive PAX commit against that pin and checks the complete archive bytes
against the reviewed checkout's digest. The Core assembly is independently
checked against its original NuGet digest; this does not reproduce its upstream
build or prove that the source produced those binary bytes.

The Dapper/Dapper.AOT notices and Core's third-party notices reference Apache 2.0.
The complete authoritative [Apache licence text](https://www.apache.org/licenses/LICENSE-2.0.txt)
is included once at `dependency-notices/Apache-2.0.txt` alongside the original
upstream notices. These bytes and all stock SQL resources are checkout-stable;
the narrow `.gitattributes` rules preserve their original line endings and notice
whitespace. First-party guards, manifests and documentation retain normal checks.

Recipients may modify these LGPL libraries and replace/relink the corresponding
shared assemblies for their own use. No LearnStack term restricts reverse
engineering needed to debug those modifications. Extract the matching archive,
follow its upstream build instructions/project files and build compatible shared
assemblies (Core/PostgreSql netstandard2.0; NetCore netstandard2.1). Keep the public
API/assembly identity compatible. Stop the host, back up the original assembly,
replace `Hangfire.Core.dll`, `Hangfire.NetCore.dll` and/or
`Hangfire.PostgreSql.dll` in the publish directory, and restart the framework
host. A container recipient can do the same in a derived image. Rebuilding
LearnStack against a modified compatible library is also permitted; the source
project's PackageReferences are ordinary removable references, with no signature
or checksum enforcement at runtime. Production qualification of a changed provider
remains the deployer's responsibility.

First restore and build the solution in Release, then publish the API to a fresh
directory. The verifier needs the API and referenced Infrastructure assets from
that same build. Ordinary framework-dependent output is the qualified format:

```sh
dotnet restore backend/LearnStack.slnx
CI=true dotnet build backend/LearnStack.slnx --configuration Release --no-restore
dotnet publish backend/src/LearnStack.Api/LearnStack.Api.csproj \
  --configuration Release --no-build --no-restore --output /absolute/fresh/publish
```

Check the shared assemblies, corresponding source, licence kit and concrete
resolved dependency graph from the repository root against that output:

```sh
python3 third-party/hangfire/verify-distribution.py path/to/publish \
  --assets backend/src/LearnStack.Api/obj/project.assets.json \
  --infrastructure-assets backend/src/LearnStack.Infrastructure/obj/project.assets.json
```

Run the verifier from the reviewed repository checkout. Its four checked-in
manifests are the qualification baseline; the publish kit's manifest copies must
match them byte for byte. Changing a published file together with its published
manifest cannot establish a new baseline. The verifier refuses to qualify the
publish kit that contains itself. The checkout and verifier themselves remain
trusted inputs to this offline check.

The verifier checks both linked API/Infrastructure build graphs alongside the
published graph: ASP.NET Core prunes Hosting from the API graph and publish
output; the referenced Infrastructure graph resolves its exact pin. It records the
runtime framework reference and does not infer the installed runtime patch from a
NuGet pin. Source archive hashes and recorded PAX commits, and licence hashes,
are verified. Dapper/Dapper.AOT graph versions must match their versioned notices.
Original-distribution qualification compares the four shared assemblies with the
original NuGet bytes;
`--allow-replacements` records recipient-modified assemblies instead. This offline
check imposes no runtime restriction on replacement assemblies.

Run `verify-distribution-controls.py` with the same publish/asset arguments for
negative controls: wrong build/shipped pins, absent/corrupt source and licences,
including the internally merged Cronos source/notice/pin, missing/modified shared
assemblies, file/manifest co-tampering, mismatched archive commit identity, absent
framework reference, and explicit recipient-replacement inspection. It mutates
only temporary copies and emits its receipt to stdout.

The existing backend CI job performs a fresh Release publish and runs both
verifiers as a failure gate before its tests. Its artifact includes only the JSON
receipts alongside test results. This checks original distribution material and
recipient-replacement inspection; it does not execute a replacement assembly or
prove API startup. The job's existing twenty-minute ceiling is unchanged.

Isolated maintenance/timeout decision experiments and their prerequisites live in
the source checkout at `third-party/hangfire/qualification/README.md`. They are not production initialization
or substitutes for the granted-role and actual-worker regression gates.
