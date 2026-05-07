# 🎯 Admin Aimbot Snap Pro

Professional admin aim assist plugin for Counter-Strike 2 servers with **FUNPLAY Ray-Trace** integration.

---

## ✨ Features

- 👁️ **SnapViewAngles Integration:** Uses the CS2 engine's built-in bot view angle function. Prevents model "glitches" or stutters compared to traditional Teleport methods. If the signature is not found, an automatic Teleport fallback activates.
- 🧱 **Advanced Wall Check:** Flawless ray tracing at the game engine level thanks to the FUNPLAY Ray-Trace infrastructure. If there's a physical wall between you and the target, it won't lock.
- 🎯 **Smart Target Selection (FOV & Distance):** Selects the enemy closest to your field of view (FOV) and shortest in distance with a precise scoring algorithm.
- 📏 **Dynamic Height & Crouch Detection:** Dynamically adjusts the crosshair height (eye level) by instantly analyzing the crouching status of both the user and the target.
- 🔍 **2-Target (Head + Chest) Visibility Test:** Applies an optimized 2-point trace check to verify target visibility. It checks the head first; if the head is blocked, it directly targets the chest.
- 🌊 **Smooth Aim:** Provides a much more natural lock-on to the target with a smooth factor adjustable via the configuration file.
- 🛡️ **Recoil (AimPunch) Reset:** Weapon recoil (AimPunch / AimPunchVelocity) is detected and stable targeting is provided.
- 👑 **Admin Authorization System:** To maintain player balance, it can only be used by server administrators. The required permission flag is fully configurable (default: `@css/generic`).

---

## ⚙️ Requirements

Ensure your system meets the following requirements for the plugin to work smoothly:

| Component | Minimum Version | Notes |
|---------|-----------------|--------|
| **Counter-Strike 2 Server** | Latest Version | - |
| **Metamod:Source** | v2.x | - |
| **CounterStrikeSharp** | v1.0.362+ (API v80+) | Latest API recommended |
| **.NET Runtime** | 8.0 | Required for CSSharp |
| **FUNPLAY Ray-Trace** | v1.0.3+ | [Download (GitHub)](https://github.com/FUNPLAY-pro-CS2/Ray-Trace/releases) |

---

## 🚀 Installation Steps

### 1. FUNPLAY Ray-Trace Installation (REQUIRED)
This module is absolutely necessary to prevent aiming through walls. Upload the downloaded files to your server as follows:
```text
game/csgo/addons/
├── RayTrace/
│   └── bin/linuxsteamrt64/RayTrace.so  (or RayTrace.dll)
└── metamod/
    └── RayTrace.vdf
```

### 2. GameData (Signature) File
Create a file named `Aimbot.json` and place it in the following location:
`game/csgo/addons/counterstrikesharp/gamedata/Aimbot.json`

```json
{
    "CCSBot_SnapViewAngles": {
        "signatures": {
            "library": "server",
            "windows": "48 89 5C 24 ? 48 89 74 24 ? 48 89 7C 24 ? 55 48 8D 6C 24 ? 48 81 EC ? ? ? ? 48 8B DA 48 8B F1 48 8D 55",
            "linux": "55 48 89 E5 41 57 41 56 41 55 41 54 53 48 89 FB 48 89 F7 48 81 EC ? ? ? ? E8 ? ? ? ? 48 8B 93"
        }
    }
}
```

### 3. Compiling & Installing the Plugin
If you are compiling the open-source code, run the following commands in the project directory:
```bash
dotnet restore
dotnet build -c Release
```
Move the resulting `Aimbot.dll` file to the following directory on your server:
`game/csgo/addons/counterstrikesharp/plugins/Aimbot/Aimbot.dll`

**Then restart your server.** If the installation is successful, you will see log messages in the console indicating the plugin has loaded.

---

## 🎮 Usage and Commands

The following commands can be used via in-game chat (`!`) or console (`css_`):

| Command | Console Equivalent | Description |
|-------|------------------|---------|
| `!aim` | `css_aim` | Toggles the aimbot assist feature on/off. |
| `!tracetest` | `css_tracetest` | Sends a ray in the direction you are looking, tests obstacles and target entities. |
| `!aimdebug` | `css_aimdebug` | Prints the plugin's status, trace logs, and target selection decisions to the screen. |

---

## 🛠️ Configuration

When the plugin runs for the first time, it automatically creates a configuration file:
`game/csgo/addons/counterstrikesharp/configs/plugins/Aimbot/aimbot_config.json`

```json
{
  "SmoothFactor": 0.5,
  "FOV": 360.0,
  "MaxDistance": 5000.0,
  "AdminFlag": "@css/generic"
}
```

- **`SmoothFactor`**: The camera's lock-on speed to the target (`0.0` slow, `1.0` instant/snapping).
- **`FOV`**: Determines the angle in degrees of your crosshair within which targets will be detected (`360.0` covers everywhere including behind you).
- **`MaxDistance`**: Expresses how far the target will be detected in in-game units (`5000.0` is a wide range).
- **`AdminFlag`**: Minimum admin permission required to use the aimbot commands (e.g., `@css/generic`, `@css/root`).

---

## ⚠️ Important Warnings

> [!WARNING]
> **This plugin is designed SOLELY for ADMINISTRATOR use!**
> Do not give the configured `AdminFlag` permission to normal players. Remember that it may conflict with anti-cheat systems (VAC, etc.) and create an imbalance in community servers to avoid disrupting the fair gaming environment.

## 👨‍💻 Developer

**guccukCENEVAR** - [My GitHub Profile](https://github.com/guccukCENEVAR)

*This project is completely for educational and management facilitation purposes. The consequences of its use are solely the responsibility of the server owner.*
