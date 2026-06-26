# FITA Frontend README

## 0. Project Information
- Unity Editor Version : 6000.1.12f1
- Device               : Meta Quest 3
- OS                   : Meta Horizon OS v2.3
- Development Period   : Nov.2025 - May.2026
- Developer(Unity)     : Jonghyun Lee (totowa2001@gmail.com)
- Advisor              : Prof. Kukjin Jang (Department of Computer Engineering, Hongik University)

© 2026. Fita. All rights reserved.



## 1. Project File Hierarchy
```
C:/Unity Project/FITA_20251112
├── Assets
├── Library
├── Logs
├── Packages
├── ProjectSettings
└── UserSettings
```

> [!WARNING]
- **Before opening the project**
- **Caution 1. Library folder is generated automatically when Unity editor opened, but 'Library.zip' can be unziped and be used instead of automatic generation. (Use if generation gets to long or project crashes)**
- **This is because Library folder's size was too big to upload directly to GitHub with 17.3GB in total**

- **Caution 2. Move entire folder of this repository into 'Unity Project' of your local directory, and change the folder name 'Unity' into 'FITA_20251112'.**



## 2. Unity Scenes
- Scene1      : Login Scene
- Scene2_Test : Scene file for Scene2 (following scene of Scene1). Fire alarm sound scene
- Scene_Test  : Scene file for Scene3 (following scene of Scene2_Test). Evacuation scene.
- Scene_Admin : Scene for admin. Construction & Destruction of Spatial Anchors.


## 3. Scripts
### Scripts Folder Hierarchy
```
FITA_20251112/Assets/Scripts
├── Anchor        : scripts for construction/destruction/localization of Spatial Anchors.
├── Boundary      : scripts for boundaryless space use.
├── Head lock UI  : scripts for head lock GUI (gauge, toast alarm)
├── Scene1        : scripts for login scene (Scene 1)
├── Scene3        : scripts for entire evacuation process (floating objects, fire spreading, ending and ect.)
├── Server        : scripts for server connection.
└── Yolo          : scripts for YOLO object detection.
```


For more informations, contact to **totowa2001@gmail.com**
