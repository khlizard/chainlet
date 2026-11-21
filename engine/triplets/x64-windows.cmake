# vcpkg の標準の x64-windows に、パスを消す指定を加えたもの（scripts/build.ps1 が VCPKG_OVERLAY_TRIPLETS で使わせる）。
# liblo.dll に埋め込まれる __FILE__ と pdb のパスから、ビルドした PC のフォルダ（ユーザー名を含む）を消す。
set(VCPKG_TARGET_ARCHITECTURE x64)
set(VCPKG_CRT_LINKAGE dynamic)
set(VCPKG_LIBRARY_LINKAGE dynamic)

# 末尾に \ を付けない（vcpkg が続けて渡す ; をエスケープしてしまい、指定が壊れる）。
# 残るのは「\build\...」のようなリポジトリ内のパスだけになる
get_filename_component(_chainlet_root "${CMAKE_CURRENT_LIST_DIR}/../.." ABSOLUTE)
file(TO_NATIVE_PATH "${_chainlet_root}" _chainlet_root)
set(VCPKG_C_FLAGS "/d1trimfile:${_chainlet_root}")
set(VCPKG_CXX_FLAGS "/d1trimfile:${_chainlet_root}")
set(VCPKG_LINKER_FLAGS "/PDBALTPATH:%_PDB%")
