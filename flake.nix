{
  description = "WSL2 pinentry for Pinentry for Windows (pfw)";

  inputs = {
    nixpkgs.url = "github:NixOS/nixpkgs/nixpkgs-unstable";
  };

  outputs =
    { self, nixpkgs }:
    let
      supportedSystems = [
        "x86_64-linux"
        "aarch64-linux"
      ];
      forAllSystems = nixpkgs.lib.genAttrs supportedSystems;
      commitSha = self.shortRev or "dirty";
      lastModified = self.lastModifiedDate or "19700101";
      commitDate = "${builtins.substring 0 4 lastModified}-${builtins.substring 4 2 lastModified}-${
        builtins.substring 6 2 lastModified
      }";
      packagesFor =
        pkgs:
        let
          source = {
            src = self;
            inherit commitSha commitDate;
          };
          pfw-tunnel = pkgs.callPackage ./nix/pfw-tunnel.nix source;
          pfw = pkgs.callPackage ./nix/pfw.nix (source // { availableModules.tunnel = pfw-tunnel; });
        in
        {
          inherit pfw pfw-tunnel;
          pfw-relay = pkgs.lib.warn "the package pfw-relay is now called pfw" pfw;
        };
    in
    {
      packages = forAllSystems (
        system:
        let
          packages = packagesFor nixpkgs.legacyPackages.${system};
        in
        packages // { default = packages.pfw; }
      );

      apps = forAllSystems (system: {
        pfw = {
          type = "app";
          program = "${self.packages.${system}.pfw}/bin/pfw";
          meta = self.packages.${system}.pfw.meta;
        };
        default = self.apps.${system}.pfw;
      });

      overlays.default = final: _prev: packagesFor final;

      checks = forAllSystems (
        system:
        let
          inherit (self.packages.${system}) pfw pfw-tunnel;
          withTunnel = pfw.withModules (m: [ m.tunnel ]);
        in
        {
          modules = nixpkgs.legacyPackages.${system}.runCommand "pfw-modules-check" { } ''
            export HOME="$TMPDIR"
            ${pfw}/bin/pfw --version | grep -F ' v${pfw.version} '
            ${withTunnel}/bin/pfw --version | grep -F ' v${pfw.version} '
            ${withTunnel}/bin/pfw tunnel --version | grep -F ' v${pfw-tunnel.version} '
            ${withTunnel}/bin/pfw module list | grep -F 'PFW_MODULES_DIR'
            touch "$out"
          '';
        }
      );

      devShells = forAllSystems (
        system:
        let
          pkgs = nixpkgs.legacyPackages.${system};
        in
        {
          default = pkgs.mkShell {
            packages = with pkgs; [
              dotnetCorePackages.sdk_10_0
              nuget-to-json
            ];
          };
        }
      );
    };
}
