
# OpenViva

Viva, formally OpenViva, is an open-source continuation of Viva Project, originally made by Sir Hal. It is a VR and non-VR compatible game where you can interact with your very own AI anime character. The game features advanced AI simulation that can interact and respond to many of your actions in a dynamic way through inverse kinematics, complex behaviors, and currently over 200 animations. The character's mood is dynamic and responds to how you treat it, allowing you to play with it, feed it, or just be friends with it.

# Notice
We want to get the ball rolling again. In order to do so, we made this new repository to get ourselves organized and increase productivity. This should also help us avoid confusion.
This repository was made after the V0.3.0 update.

Versions going past 0.3.0 are based upon a complete rewrite of the game using the original assets of the older Viva Project plus a few new ones custom made specifically for this game. 

# Community
We are the OpenViva team, a group dedicated to continuing Viva project as a free and open-source game under the name Viva.
 
Our goal is to polish 0.8.03 and replace any and all third-party paid assets with either free or custom assets. All assets and scripts are available to anyone who wants to download them or fork the project on our GitHub. 

If you have any questions or want to help us, you can join our community on [Discord](https://discord.com/invite/w7rFnssghW). To get character cards and clothing, please visit our [Website](https://viva-project.org).

# Developers Wanted
We are always looking for more developers to join our team and help us improve the game. If you have the skills and are interested in contributing, please contact us on our Discord.

# Localization
Note that localization is currently disabled due to the rewrite. For now, all that can be used in English.
We currently have translations for:
- English
- Russian
- Hungarian 
- Turkish
- Romanian
- German
- Slovakian
- Spanish (Latin American)
- Spanish (Spain)
- French 


# Prerequisites for Development

Required:
- Unity 6000.3.22f1

Recommended:
- Visual Studio (2022 or 2026) or any other C# IDE (Programming)
- Visual Studio Git or GitHub Desktop (For better Git management)
- Blender (3D modeling)
- Krita (2D art)

### Third-Party, Licensed & Restricted Assets/Packages
Upstream retains several third-party, commercial, or IP-restricted assets and packages (most of which are not redistributed in the public repository). This fork **does not remove** upstream's support for those packages—instead, it **decouples hard compile-time dependencies and provides open-source alternatives/fallbacks** (while keeping `.gitignore` rules for local paid/IP-restricted files) so anyone can cleanly clone, compile, and develop out of the box:

* **Cloth & Dynamic Physics Simulation (`Magica Cloth 2` / `Dynamic Bone`):**
  * *Status:* Commercial Unity Asset Store packages are excluded from tracking. `PhysicsAttacher` is decoupled from hard `MagicaCloth2` dependencies and falls back cleanly, alongside an embedded open-source `com.unity.springbone` (UnityChan SpringBone) integration and `RagdollAnimator2_Stub`.
* **Skybox & Environment (`Fantasy Skybox FREE`):**
  * *Status:* Unity Asset Store EULA skybox textures are excluded. This fork integrates an open-source `AdvancedProceduralSkybox` with `DayNightCycle` and custom procedural moon/star shaders as a drop-in fallback.
* **Character IP, Meshes & Voice Lines:**
  * *Status:* Copyrighted character likenesses, models, and voice packs are excluded from the repository (see the IP notice below). This fork provides clean default humanoid/clothing assets (`default_body.fbx`, modular `Assets/Models/clothes/`) and a runtime steganographic `.png` / `.viva` character card loader (`Dolls` / `Stegosaurus`) so community-provided cards work without bundling copyrighted IP.
* **Legacy Editor Tooling (`nTools / Prefab Painter`):**
  * *Status:* Dead references to obsolete commercial editor scripts that broke fresh clones were stripped so the project compiles cleanly.

## Fork Scope & Upstream Compatibility

This fork builds upon `OpenViva/OpenViva_Official` (`dev`) while **maintaining compatibility with upstream** so useful improvements can be shared or adopted back into the main project if desired. Its focus areas are:

* **Clone-and-Build Accessibility:** Providing open-source fallbacks and decoupled integrations so contributors can compile and test without paid packages or restricted assets.
* **Framework-First Character Pipeline:** Runtime `.png` / `.viva` card loading, cross-rig blendshape translation, and active ragdoll / spring-bone physics on clean default rigs.
* **VR & Desktop Parity:** Unified physical hand/object interactions, mechanical doors/latches, and seamless runtime VR/Desktop mode switching.

For a detailed technical breakdown of all functional additions and differences compared to `upstream/dev`, see [FORK_CHANGES.md](FORK_CHANGES.md).


## Licensing & Intellectual Property (IP)

### Source Code
This repository is based on the original Viva source code shared publicly by Sir Hal with permission to continue development. The source code, custom tools, and scripts developed by the OpenViva community are released under the [MIT License](LICENSE).

### Character IP, Companion Models & Commercial Use Disclaimer
While this repository is freely distributed under the **MIT License**, the MIT license inherently grants downstream developers the freedom to modify, redistribute, and even utilize the software for **commercial purposes**. 

Because of this legal scope, **copyrighted character IP, meshes, models, and voice lines are intentionally omitted from this repository**:

1. **Incompatible with Permissive Licensing:** Third-party character designs, likenesses, meshes, and voice clips, such as those inspired by or extracted from copyrighted franchises are protected intellectual property. They cannot legally be re-licensed under an open-source permissive license such as MIT, nor can they be conveyed for commercial redistribution.
2. **Preventing Downstream Legal Conflicts:** If copyrighted character assets were bundled directly into the MIT-licensed repository, downstream developers or creators utilizing the project under MIT terms could unknowingly face trademark and copyright infringement liabilities.
3. **Framework-First Architecture:** OpenViva is designed as a modular character AI and interaction engine. The repository contains the core inverse kinematics, behavior state machines, shaders, and interaction mechanics. Developers and players are expected to provide their own original humanoid models (e.g., custom VRoid models, original Blender rigs) and voice packs.
4. **Commercial Compliance Notice:** Anyone forking, adapting, or creating commercial products based on OpenViva is strictly responsible for providing 100% original, appropriately licensed, or royalty-free 3D character models, textures, animations, audio, and plugins.

