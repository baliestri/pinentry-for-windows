{
  lib,
  buildDotnetModule,
  dotnetCorePackages,
  src ? ../.,
  version ? "2.3.1",
  commitSha ? "0000000",
  commitDate ? "unknown",
}:

buildDotnetModule {
  pname = "pfw-relay";
  inherit version src;

  projectFile = "src/PinentryForWindows.Relay/PinentryForWindows.Relay.csproj";
  nugetDeps = ./deps.json;

  dotnet-sdk = dotnetCorePackages.sdk_10_0;
  dotnet-runtime = dotnetCorePackages.runtime_10_0;

  executables = [ "pfw-relay" ];

  # systemd and gpg-agent must start this wrapper: the program inside it cannot find the .NET runtime by itself.
  makeWrapperArgs = [
    "--set"
    "PFW_RELAY_LAUNCHER"
    "${placeholder "out"}/bin/pfw-relay"
  ];

  postPatch = ''
    rm -f src/PinentryForWindows.Relay/packages.lock.json
  '';

  dotnetRestoreFlags = [
    "-p:PublishAot=false"
    "-p:RestorePackagesWithLockFile=false"
  ];

  dotnetFlags = [
    "-p:PublishAot=false"
    "-p:RestorePackagesWithLockFile=false"
    "-p:Version=${version}"
    "-p:AssemblyVersion=${version}.0"
    "-p:FileVersion=${version}.0"
    "-p:CommitSha=${commitSha}"
    "-p:CommitDate=${commitDate}"
  ];

  meta = with lib; {
    description = "WSL2 relay for Pinentry for Windows (Assuan pinentry, S.gpg-agent.extra and SSH agent bridge)";
    homepage = "https://github.com/baliestri/pinentry-for-windows";
    license = licenses.zlib;
    platforms = [
      "x86_64-linux"
      "aarch64-linux"
    ];
    mainProgram = "pfw-relay";
  };
}
