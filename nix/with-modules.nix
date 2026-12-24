{
  lib,
  runCommand,
  makeWrapper,
  pfw,
  modules,
}:

runCommand "pfw-with-modules-${pfw.version}"
  {
    nativeBuildInputs = [ makeWrapper ];
    inherit (pfw) meta;
  }
  ''
    mkdir -p "$out/bin" "$out/share/pfw/modules"
    ${lib.concatMapStringsSep "\n" (
      module: ''ln -s ${module}/share/pfw/modules/* "$out/share/pfw/modules/"''
    ) modules}
    makeWrapper ${lib.getExe pfw} "$out/bin/pfw" \
      --set PFW_MODULES_DIR "$out/share/pfw/modules" \
      --set PFW_RELAY_LAUNCHER "$out/bin/pfw"
  ''
