{
  description = "WSL2 relay for Pinentry for Windows (pfw-relay)";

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
      commitDate = "${builtins.substring 0 4 lastModified}-${builtins.substring 4 2 lastModified}-${builtins.substring 6 2 lastModified}";
    in
    {
      packages = forAllSystems (
        system:
        let
          pkgs = nixpkgs.legacyPackages.${system};
          pfw-relay = pkgs.callPackage ./nix/pfw-relay.nix {
            src = self;
            inherit commitSha commitDate;
          };
        in
        {
          inherit pfw-relay;
          default = pfw-relay;
        }
      );

      apps = forAllSystems (system: {
        pfw-relay = {
          type = "app";
          program = "${self.packages.${system}.pfw-relay}/bin/pfw-relay";
          meta = self.packages.${system}.pfw-relay.meta;
        };
        default = self.apps.${system}.pfw-relay;
      });

      overlays.default = final: _prev: {
        pfw-relay = final.callPackage ./nix/pfw-relay.nix {
          src = self;
          inherit commitSha commitDate;
        };
      };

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
