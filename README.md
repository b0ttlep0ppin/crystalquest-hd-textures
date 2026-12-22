# Crystal Quest HD Textures

A small Windows program that sharpens the zone textures in **your own** EverQuest RoF2 folder, using an AI upscaler that runs on your graphics card. It was made for [Crystal Quest](https://crystalquesteq.net), a custom EverQuest server, and covers the zones that are open there.

**There are no EverQuest files in this repository or in the download.** The program works on the files a player already has, and uploads nothing.

**Download:** [CrystalQuestHD.zip](https://crystalquesteq.net/assets/CrystalQuestHD.zip) (32 MB). Instructions are in [hd_tool/README.txt](hd_tool/README.txt).

## What it does

1. Gets the current zone list from the website, or uses the one built into the program if it can't. When new zones open, running the program again does only those.
2. Checks each zone file against the checksums in that list. Files that aren't the standard version are left alone.
3. Reads the textures out of the `.s3d` archives and upscales them with [Real-ESRGAN](https://github.com/xinntao/Real-ESRGAN) (`realesrgan-x4plus`): 4x for most, 2x for the ones that were already fairly large.
4. Keeps see-through edges clean, makes smaller copies (mipmaps) for distance, and compresses the result to DXT.
5. Fixes a few problems along the way:
   - **Name clashes.** The client matches textures, materials and sprites by name and keeps the first one it loads, so some zones showed the wrong picture. Those names get changed, at the same length so nothing moves.
   - **Stretched ground.** The Karanas stretch one small picture over 300 to 400 units. Those pictures, and some cliffs and lava elsewhere, get fine close-up grain in their own colors.
   - **Uneven sharpness.** Some of Guk's stone has soft patches that look out of focus once sharpened, so those are evened out.
6. Checks every rebuilt file, and only then saves the originals and puts the new files in place. One button puts everything back.

It also raises the client's texture memory limit, through its own copy of the memory settings file. It won't start unless `eqgame.exe` has the [4GB patch](https://ntcore.com/4gb-patch/), because the client is 32-bit.

## What's in here

| Folder | What it is |
|---|---|
| `hd_tool/src` | The program (C#, .NET Framework 4.8, so there's nothing for players to install) |
| `hd_tool/data/plan.txt` | The zone list: what to do with each file. Names, sizes and checksums only. The program reads the newest one from the website |
| `hd_tool/make_plan.py` | Writes `plan.txt` |
| `upscaler` | The Python and C scripts the textures were first worked out with. `make_plan.py` compares their results with the originals |

## Building the program

You need the C# compiler from Visual Studio 2022 Build Tools, and Git Bash.

```
bash hd_tool/build.sh
```

That makes two programs in `hd_tool/build`: `Crystal Quest HD.exe` is the one with a window, and `hdtool.exe` is a command line version for testing.

To upscale anything, put an `upscaler` folder beside the program with these files from the [Real-ESRGAN Windows release](https://github.com/xinntao/Real-ESRGAN/releases/tag/v0.2.5.0) (`realesrgan-ncnn-vulkan-20220424-windows.zip`): `realesrgan-ncnn-vulkan.exe`, `vcomp140.dll`, and `realesrgan-x4plus.bin` and `realesrgan-x4plus.param` in a `models` folder.

Test on a **copy** of an EverQuest folder:

```
hdtool.exe <folder> look                     what it would do
hdtool.exe <folder> zones=najena noinstall   build one zone without putting it in place
hdtool.exe <folder> undo                     put the originals back
```

## Adding zones

The scripts in `upscaler` need Python with numpy, and `build.bat` to compile `texkit.dll`. Always start from original zone files, or you'll upscale textures that were already upscaled. Each script says how to run it at the top or where it reads its arguments.

1. Add the zone to `open_zones.txt`.
2. `upscale_zones.py`: `scan`, `prep`, run Real-ESRGAN from the work folder's `in` to `out`, `finish`, `pack`. Then `verify_pack.py`.
3. `find_name_clashes.py` and `fix_names.py`, then `find_material_clashes.py` and `fix_materials.py`. Do these after every repack.
4. If the ground looks smeared up close, check it with `measure_stretch.py`, then use `ground_detail.py` or `stretch_detail.py`.
5. `make_plan.py` to add the zone to `plan.txt`. Zones that are already in the list are kept, so the new one can be done on its own.
6. Put the new `plan.txt` on the website. The program itself only needs a new release when its code changes.

## Credits

The upscaler is Real-ESRGAN by Xintao Wang and others, and Real-ESRGAN-ncnn-vulkan, which builds on work by nihui. Their licenses are in the download.

EverQuest is a registered trademark of Daybreak Game Company LLC. This project is not affiliated with Daybreak.
