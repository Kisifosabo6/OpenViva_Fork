# Fork Enhancements & Functional Differences (vs. Upstream `dev`)

This document summarizes the **functional additions, refactors, and tooling changes** in this fork compared to `OpenViva/OpenViva_Official` (`upstream/dev` at `c5312543`), intentionally omitting scene-specific layout, lighting, and lightmap tweaks.

The overarching goals of this fork are:
1. **Clone-and-build accessibility** — decoupling hard compile-time dependencies on paid/proprietary packages and providing open-source fallbacks/alternatives while maintaining upstream compatibility.
2. **Runtime character loading without copyrighted IP** — loading community `.png` / `.viva` character cards onto clean default meshes.
3. **Physical VR & Desktop interaction parity** — PhysX hands, mechanical doors/latches, and runtime VR/Desktop switching.
4. **In-editor & runtime developer tooling** — animation previewing, scene collision setup, and day-night/skybox tools.

---

## 1. Dolls & Steganographic PNG Character System
* **Runtime PNG Card Loader (`Assets/Scripts/Dolls/`):**
  * `Stegosaurus`, `Stegosaurus.Doll`, `Stegosaurus.Job`, `Stegosaurus.Job.DecodeDollModel`, `DollByteStream`, and `DollCardTextureSerializer` decode character models, textures, and outfits directly from steganographic `.png` cards at runtime.
* **In-Game Browser & Mirror UI:**
  * `DollCardBrowser`, `DollMirrorMenu`, `DollPageScroller`, `DollPreviewViewport`, and `DollPoseCache` provide an interactive mirror menu for browsing, previewing, and spawning `DollInstance` / `DollModel` characters.
* **Clean Default Body & Clothing Assets (`Assets/Materials/Dolls/`, `Assets/Models/clothes/`, `Assets/Prefabs/Dolls/`):**
  * Includes `DefaultDoll.prefab`, cleaned `default_body.fbx`, `default_armature.fbx`, `DollAC.controller`, `DollAvatar.asset`, default clothing/shoe materials and textures, plus modular clothing meshes (`Assets/Models/clothes/`: blouse, tshirt, shirt, skirt, swimsuit, spats, stockings, towelWrap, sandals, shoe, sunhat, bracelet) as clean, redistributable defaults.

## 2. Character AI, Active Ragdoll, Hair Physics & Blendshapes
* **AI & Physical Reactions (`Assets/Scripts/Characters/`):**
  * Added `CharacterAI`, `CharacterPhysicalReaction`, and `CharacterHandPullTarget`, backed by the embedded `Packages/UnityEssentials.Humanoid.ActiveRagdoll/` package (`AnimationFollowing`, `SlaveController`, `CollisionDetector`, `HumanoidSetUp`).
* **Open-Source Hair & Cloth Physics:**
  * Embedded `Packages/com.unity.springbone/` (UnityChan SpringBone with translated English editor UI).
  * Decoupled `Assets/Scripts/Characters/Testing/PhysicsAttacher.cs` from the proprietary `MagicaCloth2` package, with clean runtime fallbacks and `RagdollAnimator2_Stub.cs`.
* **Cross-Rig Facial Blendshape Translator (`Assets/Scripts/Characters/BlendshapeTranslator.cs`):**
  * Translates facial animation curves across rig conventions (NEB, VRM/Fcl, VRChat, ARKit) with keyword fallbacks and `BlendshapeProxyMesh` exclusion.
* **In-Game Animation Tester (`Assets/Scripts/Characters/Testing/CharacterAnimationOverlay.cs`, `Assets/Scripts/Dev/Editor/AnimationTesterMenu.cs`):**
  * `PlayableGraph`-based `OnGUI` overlay (`OpenViva > Dev > Animation Tester`, toggled with `F8`).
  * Supports targeting Ragdoll, `.viva`, and Steganograph (`DollInstance`) characters, isolating facial blendshape curves, freezing head/neck tracking, and pausing/resuming clips.

## 3. Unified VR & Desktop Physical Interaction System
* **Core Interaction Framework (`Assets/Scripts/Interaction/`):**
  * `PhysicsHand`, `HandGrabSystem`, `HandAnimator`, `GrabbableItem`, `IInteractable`, `IGestureReceiver`, `PlayerKB_GrabController`, `PlayerVR_GrabController`, `PlayerVR_Locomotion`, and `VRFixedBodyPositionEvaluator`.
  * See `Assets/Scripts/Interaction/SETUP_GUIDE.md` for component wiring.
* **Mechanical Doors, Handles & Latches (`Assets/Scripts/Interaction/Mechanics/`, `Assets/Prefabs/Buildings/`, `Assets/Audio/House/SFX/`):**
  * `PhysicsDoorHandle`, `MechanicalLatch`, `MechanicalRotator`, `MechanicalSlider`, `MechanicalPart`, and `InteractCandle` for PhysX-driven doors, closet handles, windows, and latches, wired to `doorProp1/2.prefab`, `windowProp1-3.prefab`, and door open/close SFX (`doorOpen1-2.wav`, `doorClose1-3.wav`).
* **Input Actions & Outline Feedback (`Assets/PlayerControls.inputactions`, `Assets/3rd Party/QuickOutline/`):**
  * Extended `PlayerControls` input bindings for desktop/VR interactions and adjusted `QuickOutline` (`Outline.cs`) for interactable highlighting.
* **Desktop Parity & Physics Fixes (`Assets/Scripts/PlatformDependant/Desktop/`):**
  * Added `DesktopHandDriver`, `DesktopCrosshair`, and `DesktopGestures`.
  * Fixed `PlayerKB_GrabObject` drop gravity, scale corruption on re-grab, and camera pushback/hand collision decoupling.
* **Runtime VR/Desktop Switching & Book Pause Menu (`Assets/Scripts/Player/SwitchInputMode.cs`, `Assets/Scripts/UI/PauseMenu.cs`):**
  * Hot-swaps between VR and Desktop input modes without breaking cameras or interactables.
  * `PauseMenu` dynamically binds `LeftPage` / `RightPage` canvases to armature leaf bones (`book_r/UI_l`, `book_l/UI_r`) with automatic `GraphicRaycaster` initialization.

## 4. Procedural Skybox, Day-Night Cycle & Rendering
* **Procedural Skybox (`Assets/3rd Party/AdvancedProceduralSkybox/` + `Assets/Scripts/World/DayNightCycle.cs`):**
  * Ported `AdvancedProceduralSkybox` and integrated it with `DayNightCycle`, `DaylightSensor`, and `Assets/Editor/DayNightCycleEditor.cs` as an open-source fallback for the excluded `Fantasy Skybox FREE` pack.
  * Added `Assets/Shaders/Sky/StylizedMoon.shader` for procedural lunar phase shading.
* **Shaders, Reflections & Performance:**
  * Upgraded `lilToon` shader to `2.4.1`.
  * Tuned `PlanarReflection.cs`, throttled dynamic GI updates, and refined `QualitySettings.asset` (4x MSAA, shadow normal bias).

## 5. Audio & Ambiance
* **`Assets/Scripts/Audio/Ambiance/DynamicAmbianceController.cs` & `StaticAmbianceManager.cs`:**
  * Dynamic environmental sound mixing reacting to indoor/outdoor triggers and time-of-day transitions.
* **Steam Audio (`Assets/Plugins/SteamAudio/`):**
  * Configured `SteamAudioSettings.asset` and `SteamAudioListener.cs` for binaural spatial audio.

## 6. Editor & Dev Tooling, Addressables & Build Hygiene
* **Editor Utilities (`Assets/Editor/`, `Assets/Scripts/Dev/`):**
  * `InteractionSystemSetup.cs`, `SceneCollisionSetup.cs`, `HandAnimationPreviewBuilder.cs`, `HierarchySanitizer.cs`, `CameraLightLevelIndicator.cs`, `DollPrefabBuilder.cs`, `HandAnimationTester.cs`, and `RemoveMissingScripts.cs` / `Rinvos_MissingScriptsRemover.cs` improvements.
* **Addressables & Analyzer Rules (`Assets/AddressableAssetsData/`, `Assets/Default.ruleset`, `.editorconfig`):**
  * Configured Unity Addressables (`AddressableAssetSettings.asset`, `Default Local Group`) and added `.editorconfig` / `Default.ruleset` to suppress non-critical Unity Project Auditor warnings (`UDR0001`–`UDR0005`).
* **Compatibility & Build Hygiene:**
  * Stripped dead references to obsolete `nTools.PrefabPainter` scripts (`FruitCutMinigame.cs`, `PrefabPainterSettings.cs`), decoupled `MagicaCloth2` hard compile-time dependencies in favor of runtime detection/fallbacks, and expanded `.gitignore` to exclude local commercial/proprietary assets.
