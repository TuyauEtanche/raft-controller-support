# Raft Controller Support

A small [BepInEx](https://github.com/BepInEx/BepInEx) mod that turns on full controller support in the PC version of **Raft** and shows the correct **PlayStation** or **Xbox** button icons in every prompt.

Raft's PC build already contains the controller code from the console version, but on PC it never switches into it, so gamepads do nothing and prompts stay on keyboard keys. This mod:

- **Switches to controller mode automatically** as soon as you press a button or move a stick, and back to keyboard and mouse the moment you touch them.
- **Shows PlayStation icons** (Cross, Circle, Square, Triangle, Options...) when you use a DualShock 4, DualSense or DualSense Edge, and **Xbox icons** for everything else. The game ships both icon sets but always showed the Xbox ones.
- **Fixes in-world interaction prompts** (beds, chests, pickups...) that showed the wrong button icon with PlayStation pads.
- **Adds DualSense Edge support**, which the game's input library doesn't recognise on its own.

It is client-side only: it sends nothing over the network and doesn't touch saves or worlds. Other players don't need it, and it works in multiplayer.

## Requirements

- Raft on Windows (Steam). Tested on game version 1.1.01.
- [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) for Windows x64 (tested with 5.4.23). **Not** BepInEx 6.
- A controller. Tested with a DualSense Edge. Xbox and other XInput pads, DualShock 4 and DualSense use the game's own built-in support and should work too.

## Install

1. **Install BepInEx 5.** Download `BepInEx_win_x64_5.4.x.zip` from the [BepInEx releases page](https://github.com/BepInEx/BepInEx/releases) and extract it into your Raft folder, so that `winhttp.dll` sits next to `Raft.exe`.
   To find the folder: Steam → right-click Raft → Manage → Browse local files.
2. **Run Raft once and close it.** This lets BepInEx create its folders (`BepInEx\plugins`, `BepInEx\config`...).
3. **Install the mod.** Download `RaftControllerSupport.dll` from the [Releases](../../releases) page and put it in `Raft\BepInEx\plugins\`.
4. **Recommended: turn off Steam Input for Raft.** Steam → right-click Raft → Properties → Controller → "Disable Steam Input". If it stays on, Steam may show your PlayStation pad to the game as an Xbox pad, and you'll get Xbox icons.
5. Launch Raft from Steam as usual and press any button on your controller.

## Settings

After the first launch with the mod, a config file is created at `Raft\BepInEx\config\tuyauetanche.raft.controllersupport.cfg`:

| Setting | Values | Default | What it does |
| --- | --- | --- | --- |
| `Glyphs.Style` | `Auto`, `Xbox`, `PlayStation` | `Auto` | Which button icons to show. `Auto` picks PlayStation icons for Sony pads and Xbox icons for everything else. |
| `Debug.VerboseLogging` | `true`, `false` | `false` | Logs detected devices, control mode switches and icon mapping to `Raft\BepInEx\LogOutput.log`. Turn it on when reporting a problem. |

## Uninstall

- To remove only this mod, delete `Raft\BepInEx\plugins\RaftControllerSupport.dll`.
- To remove all mods, also delete `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, `changelog.txt` and the `BepInEx` folder from the Raft folder.

BepInEx doesn't modify any game files, so Steam's "Verify integrity of game files" won't remove it. Delete the files above instead.

## Troubleshooting

- **The controller does nothing.** Check that `Raft\BepInEx\LogOutput.log` exists and contains `Raft Controller Support loaded`. If the log doesn't exist, BepInEx isn't installed correctly: `winhttp.dll` must be in the same folder as `Raft.exe`.
- **Xbox icons on a PlayStation pad.** Turn off Steam Input for Raft (install step 4), or set `Glyphs.Style = PlayStation`.
- **A prompt shows the wrong icon.** Set `Debug.VerboseLogging = true`, look at the prompt in game, then open an issue and attach `LogOutput.log`. Lines starting with `No controller icon for binding` say which button name couldn't be matched.
- **After a Raft update the mod stops working.** Open an issue with the game version shown in the main menu.

## Building from source

You need the [.NET SDK](https://dotnet.microsoft.com/download) (any recent version), plus a Raft install with BepInEx 5 already in it. The project references the game's and BepInEx's DLLs straight from that folder. None of them are included in this repository.

```powershell
cd src
dotnet build -c Release -p:RaftDir="C:\Program Files (x86)\Steam\steamapps\common\Raft"
```

The plugin is written to `src\bin\Release\RaftControllerSupport.dll`.

## How it works

- Raft drives all its controller behaviour off Unity Input System's `"Gamepad"` control scheme. On PC, the `PlayerInput` component never selects that scheme on its own. The mod switches between `Gamepad` and `Keyboard&Mouse` based on which device you last used, and pairs the game's virtual menu cursor with the pad.
- The bundled Input System (1.7) only matches the original DualSense (USB ID `054C:0CE6`). The mod registers the DualSense Edge (`054C:0DF2`) with the same layout.
- In-world prompts always looked their icon up in the Xbox set, and the game's lookup renames `Square` to `X` and so on, which never matches the PlayStation set. The mod picks the set that fits your pad and looks names up correctly. Menu icons are swapped using the game's own Xbox-to-PS5 pairs.

## License

[MIT](LICENSE). This project is not affiliated with or endorsed by Redbeet Interactive or Axolot Games. Raft and its assets belong to their owners. No game files are distributed here.
