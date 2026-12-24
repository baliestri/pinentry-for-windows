{
  lib,
  buildDotnetModule,
  dotnetCorePackages,
  jq,
  src ? ../.,
  version ? "1.0.0",
  commitSha ? "0000000",
  commitDate ? "unknown",
}:

buildDotnetModule {
  pname = "pfw-tunnel";
  inherit version src;

  projectFile = "src/modules/PinentryForWindows.Module.Tunnel/PinentryForWindows.Module.Tunnel.csproj";
  nugetDeps = ./deps.json;

  dotnet-sdk = dotnetCorePackages.sdk_10_0;
  dotnet-runtime = dotnetCorePackages.runtime_10_0;

  executables = [ "pfw-tunnel" ];
  nativeBuildInputs = [ jq ];

  # As in pfw.nix, plus only the Linux target: the Windows one needs reference packs that are not used here.
  postPatch = ''
    rm -f src/*/packages.lock.json src/modules/*/packages.lock.json dotnet-tools.json
    substituteInPlace src/modules/PinentryForWindows.Module.Tunnel/PinentryForWindows.Module.Tunnel.csproj \
      --replace-fail '<TargetFrameworks>net10.0;net10.0-windows10.0.26100.0</TargetFrameworks>' \
        '<TargetFramework>net10.0</TargetFramework>'
  '';

  dotnetRestoreFlags = [
    "-p:PublishAot=false"
    "-p:EnableWindowsTargeting=false"
    "-p:RestorePackagesWithLockFile=false"
  ];

  dotnetFlags = [
    "-p:PublishAot=false"
    "-p:EnableWindowsTargeting=false"
    "-p:RestorePackagesWithLockFile=false"
    "-p:ReleaseVersion=${version}"
    "-p:CommitSha=${commitSha}"
    "-p:CommitDate=${commitDate}"
  ];

  # What pfw expects in PFW_MODULES_DIR: <name>/module.json and the executable that it names.
  postInstall = ''
    contract="$(sed -n 's/.*CURRENT = \([0-9]*\);.*/\1/p' src/PinentryForWindows.Contracts/ContractVersion.cs)"
    directory="$out/share/pfw/modules/tunnel"
    mkdir -p "$directory"
    ln -s "$out/bin/pfw-tunnel" "$directory/pfw-tunnel"
    jq --arg version "${version}" --argjson contract "$contract" \
      'del(.assets) | .version = $version | .contractVersion = $contract | .executable = "pfw-tunnel"' \
      src/modules/PinentryForWindows.Module.Tunnel/module.template.json > "$directory/module.json"
  '';

  meta = with lib; {
    description = "Forwards the Windows gpg-agent and SSH agent to WSL2, as a module of pfw";
    homepage = "https://github.com/baliestri/pinentry-for-windows";
    license = licenses.zlib;
    platforms = [
      "x86_64-linux"
      "aarch64-linux"
    ];
    mainProgram = "pfw-tunnel";
  };
}
