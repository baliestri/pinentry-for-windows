{
  lib,
  buildDotnetModule,
  callPackage,
  dotnetCorePackages,
  src ? ../.,
  version ? "2.3.1",
  commitSha ? "0000000",
  commitDate ? "unknown",
  availableModules ? { },
}:

buildDotnetModule (finalAttrs: {
  pname = "pfw";
  inherit version src;

  projectFile = "src/PinentryForWindows.Linux/PinentryForWindows.Linux.csproj";
  nugetDeps = ./deps.json;

  dotnet-sdk = dotnetCorePackages.sdk_10_0;
  dotnet-runtime = dotnetCorePackages.runtime_10_0;

  executables = [ "pfw" ];

  # gpg-agent must start this wrapper: the program inside it cannot find the .NET runtime by itself. It is a default
  # because withModules adds an outer wrapper, which then is the one to start.
  makeWrapperArgs = [
    "--set-default"
    "PFW_RELAY_LAUNCHER"
    "${placeholder "out"}/bin/pfw"
  ];

  # The lock files conflict with the restore flags below. The tool manifest only lists development tools, but the
  # build would try to restore them without network access.
  postPatch = ''
    rm -f src/*/packages.lock.json dotnet-tools.json
  '';

  dotnetRestoreFlags = [
    "-p:PublishAot=false"
    "-p:RestorePackagesWithLockFile=false"
  ];

  dotnetFlags = [
    "-p:PublishAot=false"
    "-p:RestorePackagesWithLockFile=false"
    "-p:ReleaseVersion=${version}"
    "-p:CommitSha=${commitSha}"
    "-p:CommitDate=${commitDate}"
  ];

  # pfw.withModules (m: [ m.tunnel ]) is this pfw with modules that Nix updates and removes.
  passthru.withModules =
    select:
    callPackage ./with-modules.nix {
      pfw = finalAttrs.finalPackage;
      modules = select availableModules;
    };

  meta = with lib; {
    description = "WSL2 pinentry for Pinentry for Windows (pfw)";
    homepage = "https://github.com/baliestri/pinentry-for-windows";
    license = licenses.zlib;
    platforms = [
      "x86_64-linux"
      "aarch64-linux"
    ];
    mainProgram = "pfw";
  };
})
