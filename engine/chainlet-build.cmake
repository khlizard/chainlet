# scripts/build.ps1 が CMAKE_PROJECT_INCLUDE で読み込ませる（Carla のソースには手を入れない）。
# DLL に埋め込まれる __FILE__ と pdb のパスから、ビルドした PC のフォルダ（ユーザー名を含む）を消す。
include_guard(GLOBAL)

if(MSVC)
  get_filename_component(_chainlet_root "${CMAKE_CURRENT_LIST_DIR}/.." ABSOLUTE)
  file(TO_NATIVE_PATH "${_chainlet_root}/" _chainlet_root)
  add_compile_options("/d1trimfile:${_chainlet_root}")
  add_link_options("/PDBALTPATH:%_PDB%")
endif()
