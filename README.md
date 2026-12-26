# Flax MCP — Serveur MCP complet pour Flax Engine

Contrôlez **Flax Engine** depuis n'importe quel client MCP (Qwen, Claude Desktop, Cursor, VS Code…) :
scènes, acteurs, composants, assets, scripts C#, physique, animation, audio, particules, input,
settings, captures d'écran, builds… et **l'intégralité de l'API du moteur** grâce à trois couches
d'accès complémentaires :

1. **146 outils MCP spécialisés** pour les opérations courantes et avancées (spawn, transform, hiérarchie, undo,
   compilation, graphes Visject, matériaux, rig/squelette, blend shapes, particules, terrain, feuillage, UI…).
2. **Accès générique par réflexion** : découverte de types, appel de n'importe quelle méthode,
   lecture/écriture de n'importe quelle propriété (statique ou d'instance) de l'API `FlaxEngine.*` / `FlaxEditor.*` / code jeu.
3. **Exécution de C# arbitraire dans l'éditeur** (`flax_execute_csharp`, compilé avec Roslyn contre
   tous les assemblies chargés, exécuté sur le main thread) : tout ce que le moteur expose est accessible.

Testé de bout en bout sur **Flax 1.13.7015.2** (Windows x64, .NET 11) :
- **31/31** vérifications E2E de base (pile complète client MCP → stdio → HTTP → éditeur) : création/compilation/attachement
  de script, undo/redo, raycast, création de matériau, capture d'écran renvoyée en image, exports de config par app…
- **20/20** vérifications E2E profondes : édition de graphe Visject (création de paramètre, valeurs de nœud, connexions,
  sauvegarde, suppression), rig/squelette (os, transformations, blend shapes), particules, terrain (heightmap),
  feuillage, arbre UI, navigation, casts physiques, scene animation.
- **146/146** test exhaustif par outil (`scripts/e2e-all.mjs`) : chaque outil appelé avec des arguments sûrs,
  matrice de couverture pass/warn/fail, pré-nettoyage idempotent et nettoyage complet (acteurs, assets, scripts,
  configs temporaires). Aucun outil non couvert.

---

## Architecture

```
Client MCP (Qwen, Claude, Cursor…)
        │  stdio (JSON-RPC 2.0, protocole MCP)
        ▼
flax-mcp/mcp-server          Serveur MCP Node.js/TypeScript (SDK officiel)
        │  HTTP JSON sur 127.0.0.1:8765 (loopback uniquement)
        ▼
FlaxMCP (plugin éditeur C#)  Pont HTTP + dispatch sur le main thread Flax
        │  API FlaxEngine / FlaxEditor (undo, scène, contenu, scripts…)
        ▼
Flax Editor (projet ouvert)
```

- Le plugin est un **projet Flax standard** (`Plugins/FlaxMCP/FlaxMCP.flaxproj`) avec un module jeu
  (`FlaxMCP`) et un module éditeur (`FlaxMCPEditor`), conformément au modèle officiel des plugins Flax.
- Chaque commande HTTP est exécutée sur le **main thread** de l'éditeur via `Scripting.MainThreadScheduler`
  (aucun accès concurrent à l'API native). Les opérations longues (import, capture, compilation) sont
  orchestrées sans bloquer le main thread.
- Le plugin écrit `<Projet>/Cache/flax-mcp.json` (port, projet, pid) pour la découverte automatique du port.
- Les modifications d'acteurs passent par l'**historique undo de l'éditeur** (spawn/suppression/transform/propriétés).

## Arborescence

```
flax-mcp/
├── editor-plugin/FlaxMCP/        Plugin éditeur (à copier dans <Projet>/Plugins/)
│   ├── FlaxMCP.flaxproj
│   └── Source/
│       ├── FlaxMCPTarget.Build.cs / FlaxMCPEditorTarget.Build.cs
│       ├── FlaxMCP/              Module jeu (GamePlugin)
│       └── FlaxMCPEditor/        Module éditeur : pont HTTP, handlers, Roslyn
├── mcp-server/                   Serveur MCP (Node.js ≥ 18, TypeScript)
│   ├── src/index.ts              Point d'entrée stdio
│   ├── src/client.ts             Client HTTP + découverte du port
│   ├── src/tools/*.ts            146 outils MCP
│   └── scripts/smoke.mjs         Test de fumée (sans éditeur)
│   └── scripts/e2e.mjs           Test E2E de base (éditeur requis)
│   └── scripts/e2e-deep.mjs      Test E2E profond (éditeur requis)
│   └── scripts/e2e-all.mjs       Test exhaustif des 146 outils (éditeur requis)
└── scripts/install-plugin.mjs    Installation du plugin dans un projet
```

## Prérequis

| Composant | Version |
|---|---|
| Flax Engine | 1.13+ (testé 1.13.7015.2) |
| Node.js | ≥ 18 (testé v26) |
| SDK .NET | celui requis par votre version de Flax (11 pour Flax 1.13) — uniquement pour compiler le plugin |

## Installation

### 1. Installer le plugin dans votre projet

```bash
node flax-mcp/scripts/install-plugin.mjs --project "C:/chemin/MonProjet" --build
```

Le script :
1. copie `editor-plugin/FlaxMCP` vers `<Projet>/Plugins/FlaxMCP` ;
2. ajoute la référence `$(ProjectPath)/Plugins/FlaxMCP/FlaxMCP.flaxproj` au `.flaxproj` ;
3. avec `--build`, compile le target éditeur via `Flax.Build` (chemin moteur détecté automatiquement
   depuis les `.csproj` existants, ou `--engine "C:/chemin/Flax Engine"`).

Sans `--build`, l'éditeur compilera le plugin au premier ouverture du projet.
Options : `--force` (écraser le plugin existant), `--configuration Development|Debug|Release`, `--print-config`.

### 2. Construire le serveur MCP

```bash
cd flax-mcp/mcp-server
npm install
npm run build
```

### 3. Déclarer le serveur dans votre client MCP

Configuration générique (Claude Desktop `claude_desktop_config.json`, Qwen, Cursor `.cursor/mcp.json`,
VS Code `mcp.json`…) :

```json
{
  "mcpServers": {
    "flax": {
      "command": "node",
      "args": ["C:/chemin/FlaxSamples/flax-mcp/mcp-server/dist/index.js"],
      "env": {
        "FLAX_PROJECT": "C:/chemin/MonProjet"
      }
    }
  }
}
```

Variables d'environnement (serveur et/ou plugin) :

| Variable | Rôle | Défaut |
|---|---|---|
| `FLAX_MCP_PORT` | Port du pont HTTP (fixe) | 8765 (le plugin essaie 8765→8774 si occupé) |
| `FLAX_PROJECT` | Dossier du projet ouvert dans l'éditeur → lecture de `Cache/flax-mcp.json` pour découvrir le port | — |
| `FLAX_MCP_TOKEN` | Jeton partagé exigé par le pont (en-tête `X-MCP-Token`) | aucun (loopback uniquement) |

### 4. Vérifier

```bash
npm run smoke          # handshake MCP + 146 outils + ping (sans éditeur)
# Ouvrez le projet dans Flax Editor, puis :
npm run e2e            # 30 vérifications de bout en bout
node scripts/e2e-deep.mjs   # 20 vérifications profondes (Visject, rig, particules, terrain…)
node scripts/e2e-all.mjs    # chaque outil (146) : matrice de couverture + nettoyage
```

Dans l'éditeur, un bouton **MCP** apparaît dans la barre d'outils ; la log affiche
`[FlaxMCP] HTTP bridge listening on http://127.0.0.1:8765/`.

### Menu « MCP » dans l'éditeur

Un menu de premier niveau **MCP** est ajouté à la barre de menus :

| Entrée | Effet |
|---|---|
| Démarrer le serveur MCP | Lance `node mcp-server/dist/index.js` comme processus enfant de l'éditeur (stdin maintenu ouvert, sortie journalisée dans l'éditeur) |
| Arrêter le serveur MCP | Termine le processus enfant |
| Statut du serveur MCP | Pont, PID, chemin du serveur, projet |
| Enregistrer mcp.json… | Dialogue d'enregistrement : écrit la configuration client (`mcpServers`) à l'emplacement choisi |
| Installer pour… | Sous-menu par application (fusion de l'entrée `flax` sans écraser le reste du fichier) : VS Code (`.vscode/mcp.json`, format `servers`), Cursor (`.cursor/mcp.json`), **Claude Code** (`.mcp.json` à la racine du projet), **Claude Desktop** (`%APPDATA%/Claude/claude_desktop_config.json`), **Qwen Code / CLI** (`~/.qwen/settings.json`), Qwen Code projet (`.qwen/settings.json`), Windsurf (`~/.codeium/windsurf/mcp_config.json`), Gemini CLI (`~/.gemini/settings.json`) |
| Copier la configuration MCP | Configuration JSON dans le presse-papiers |
| Choisir le chemin du serveur… | Dialogue de fichier : mémorise l'entrée du serveur dans `Cache/flax-mcp-server.json` |
| Ouvrir le dossier du serveur | Explorateur de fichiers sur le dossier du serveur |

Résolution du chemin du serveur : `FLAX_MCP_SERVER` (fichier) ou `FLAX_MCP_REPO` (racine) →
réglage utilisateur (`Cache/flax-mcp-server.json`) → recherche heuristique (`flax-mcp/mcp-server/dist/index.js`
en remontant jusqu'à 4 dossiers parents depuis le projet). À défaut, le menu propose de le choisir.

Note : le serveur MCP utilise le transport **stdio** ; les clients (Qwen, Claude, Cursor…) lancent normalement
leur propre instance via `mcp.json`. Le démarrage depuis l'éditeur sert à vérifier que le serveur fonctionne
et à le garder actif ; il reste en attente de requêtes JSON-RPC sur son stdin.
Les mêmes opérations sont disponibles sans UI via le pont : `mcp.server_start`, `mcp.server_stop`,
`mcp.server_status`, `mcp.config_targets`, `mcp.export_config {app, path?}`, `mcp.set_server_path {path}`,
et comme outils MCP : `flax_config_targets`, `flax_install_config`, `flax_server_start`, `flax_server_stop`,
`flax_server_status`.

Pour Claude Code, le fichier `.mcp.json` de projet est pris en compte au lancement de `claude` dans le dossier
du projet (approbation demandée au premier usage) ; l'entrée peut aussi être ajoutée en scope utilisateur via
`claude mcp add-json flax '<contenu de l'entrée>' --scope user`.

## Catalogue des outils (146)

### Diagnostic & projet
`flax_ping`, `flax_project_info`, `flax_save_all`

### Scènes
`flax_list_scenes`, `flax_open_scene`, `flax_close_scene`, `flax_save_scene`, `flax_create_scene`,
`flax_scene_hierarchy`, `flax_reload_scenes`

### Acteurs & préfabs
`flax_spawn_actor` (presets : empty, cube, sphere, plane, cylinder, capsule, cone, pointLight, spotLight,
directionalLight, camera, sky, skybox, decal, particleEffect, textRender, uiCanvas, audioSource, rigidBody,
boxCollider, sphereCollider, capsuleCollider, meshCollider, characterController, environmentProbe,
postFxVolume, animatedModel, terrain, foliage, spline, navMesh — ou tout type d'acteur),
`flax_delete_actor`, `flax_get_actor`, `flax_find_actors`, `flax_set_actor_transform`, `flax_rename_actor`,
`flax_reparent_actor`, `flax_duplicate_actor`, `flax_set_actor_active`, `flax_set_actor_property`,
`flax_get_actor_property`, `flax_look_at`, `flax_focus_actor`, `flax_select_actor`, `flax_get_selection`,
`flax_add_script`, `flax_remove_script`, `flax_spawn_prefab`, `flax_create_prefab`, `flax_apply_prefab`,
`flax_break_prefab_link`

### Composants (acteurs enfants + scripts)
`flax_list_components`, `flax_add_component`, `flax_remove_component`, `flax_set_component_property`,
`flax_get_component_property`

### Assets & matériaux
`flax_list_assets`, `flax_asset_info`, `flax_import_asset`, `flax_create_asset` (Material, MaterialInstance,
ParticleEmitter, ParticleSystem, Animation, AnimationGraph, CollisionData, SceneAnimation, Visual Script,
Json Asset, Physical Material… tout proxy de contenu enregistré), `flax_delete_asset`, `flax_move_asset`,
`flax_assign_material`, `flax_set_material_parameter`

### Scripts C#
`flax_list_scripts`, `flax_create_script` (templates empty/rotator/mover), `flax_read_script`,
`flax_update_script`, `flax_delete_script`, `flax_compile_scripts` (attend le résultat), `flax_compile_status`

### Éditeur
`flax_editor_state`, `flax_play`, `flax_stop`, `flax_pause`, `flax_step_frame`, `flax_undo`, `flax_redo`,
`flax_screenshot` (viewport/game/screen, **renvoie l'image PNG**), `flax_get_logs`, `flax_set_time_scale`,
`flax_refresh_assets`, `flax_bake_lightmaps`, `flax_build_navmesh`, `flax_build_csg`

### Physique
`flax_raycast`, `flax_overlap_sphere`, `flax_set_gravity`, `flax_add_force`, `flax_add_torque`

### Build / cooking
`flax_build_game` (Windows/Linux/Mac/Android/iOS/Web, Debug/Development/Release), `flax_build_status`,
`flax_cancel_build`

### Input, audio, animation, particules, settings
`flax_input_axis`, `flax_input_action`, `flax_input_key`, `flax_input_mouse_button`, `flax_input_mouse_position`,
`flax_audio_play`, `flax_audio_stop`, `flax_audio_pause`, `flax_animation_play_slot`, `flax_animation_stop_slot`,
`flax_animation_set_parameter`, `flax_particles_play`, `flax_particles_stop`, `flax_particles_pause`,
`flax_particles_reset`, `flax_particles_set_parameter`, `flax_settings_get`, `flax_settings_apply`,
`flax_create_visual_script`, `flax_bake_env_probe`

### Matériaux (approfondi)
`flax_material_parameters`, `flax_material_get_parameter`, `flax_material_info`, `flax_material_create_instance`
(+ `flax_set_material_parameter` et `flax_assign_material` ci-dessus)

### Graphes Visject (matériaux, émetteurs, graphes d'animation, visual scripts)
`flax_visject_inspect`, `flax_visject_parameter_archetype`, `flax_visject_add_parameter`, `flax_visject_add_node`,
`flax_visject_set_node_value`, `flax_visject_connect`, `flax_visject_delete_node`, `flax_visject_save`

### Rig / squelette / animation
`flax_rig_bones`, `flax_rig_bone_transform`, `flax_rig_set_bone_transform`, `flax_rig_master_pose`,
`flax_blend_shapes`, `flax_set_blend_shape`, `flax_anim_parameters`, `flax_anim_info`, `flax_anim_reset`,
`flax_scene_animation_play`, `flax_scene_animation_pause`, `flax_scene_animation_stop`
(+ `flax_animation_play_slot`, `flax_animation_stop_slot`, `flax_animation_set_parameter` ci-dessus)

### Particules / terrain / feuillage / UI / navigation / scène
`flax_particles_parameters`, `flax_particles_info`, `flax_particles_spawn`,
`flax_terrain_info`, `flax_terrain_setup`, `flax_terrain_heightmap`,
`flax_foliage_info`, `flax_foliage_add_type`, `flax_foliage_clear`,
`flax_ui_tree`, `flax_nav_info`, `flax_scene_info`

### Casts physiques supplémentaires
`flax_sphere_cast`, `flax_box_cast`, `flax_line_cast`, `flax_overlap_box`

### Administration du MCP
`flax_config_targets`, `flax_install_config`, `flax_server_start`, `flax_server_stop`, `flax_server_status`

### Accès complet à l'API du moteur
`flax_list_types`, `flax_type_info`, `flax_call_method`, `flax_get_property`, `flax_set_property`,
`flax_create_object`, `flax_create_virtual_asset`, `flax_execute_csharp`

## Accéder à TOUT le moteur

Les outils spécialisés couvrent les flux courants ; pour le reste, trois mécanismes donnent un accès exhaustif :

**1. Exécution C# (le plus puissant)** — le code est compilé par Roslyn avec tous les assemblies chargés
(moteur, éditeur, jeu, plugins) et exécuté sur le main thread :

```jsonc
// flax_execute_csharp
{
  "code": "var cam = Level.FindActor<Camera>(); cam.FieldOfView = 75; return cam.Name;",
  "usings": ["Game"]   // optionnel : accès à vos classes jeu
}
```

**2. Appel de méthodes / propriétés par réflexion** :

```jsonc
// flax_call_method — n'importe quelle méthode publique
{ "type": "FlaxEngine.Level", "method": "GetLayerName", "args": [0] }
{ "target": "MonActeur", "method": "LookAt", "args": [{ "x": 0, "y": 0, "z": 0 }] }

// flax_get_property / flax_set_property — statique ou instance
{ "type": "FlaxEngine.Physics", "property": "Gravity" }
{ "type": "FlaxEngine.Time", "property": "TimeScale", "value": 0.5 }
```

**3. Découverte d'API** — `flax_list_types` (filtres nom/assembly/type de base) puis `flax_type_info`
(méthodes avec signatures, propriétés, champs, événements, valeurs d'enum) pour explorer n'importe quel
type avant de l'appeler. Les paramètres `ref/out` ne sont pas supportés par `flax_call_method` :
utilisez `flax_execute_csharp` pour ces cas.

Conversions JSON automatiques : `Vector3`/`Float3`/`Color`/`Quaternion` (`{x,y,z,w}`), euler en degrés
(`rotation`), `Transform`, `Guid`, enums par nom, références d'assets par chemin ou GUID, acteurs par
GUID/nom/chemin hiérarchique (`Scene/Parent/Enfant`).

### Exemple : éditer un graphe de matériau

```jsonc
// 1. Créer le matériau et inspecter son graphe
{ "tool": "flax_create_asset", "arguments": { "type": "Material", "path": "Content/Materials/M_Test.flax" } }
{ "tool": "flax_visject_inspect", "arguments": { "asset": "Content/Materials/M_Test.flax" } }
// 2. Ajouter un paramètre Float public (spawn automatique du nœud « Get Parameter »)
{ "tool": "flax_visject_add_parameter", "arguments": { "asset": "Content/Materials/M_Test.flax", "name": "Intensity", "type": "Float" } }
// 3. Connecter la sortie du paramètre à une entrée du nœud Material (ids issus de inspect)
{ "tool": "flax_visject_connect", "arguments": { "asset": "...", "fromNode": 2, "fromBox": 0, "toNode": 1, "toBox": 2 } }
// 4. Sauvegarder : le paramètre devient visible dans material.list_parameters
{ "tool": "flax_visject_save", "arguments": { "asset": "Content/Materials/M_Test.flax" } }
```

## Exemples de prompts

- « Crée une scène Content/Scenes/Test.flax, ajoutes-y un sol (plane), 10 cubes disposés en cercle à 2 m du centre, une lumière directionnelle et une caméra, puis fais une capture. »
- « Écris un script Rotator qui fait tourner l'acteur autour de Y, compile-le et attache-le au cube. »
- « Importe D:/assets/robot.fbx dans Content/Models, spawn-le et assigne-lui le matériau Content/Materials/M_Robot.flax. »
- « Liste les types dérivés de Collider et montre-moi l'API de CapsuleCollider. »
- « Lance le play mode, avance de 60 frames image par image, puis stop. »
- « Construis le jeu pour Windows64 en Release dans D:/Builds/MonJeu. »

## Fonctionnement & garanties

- **Main thread** : toute commande touche l'API Flax uniquement via le scheduler du main thread ;
  timeout de 30 s si l'éditeur est occupé (dialogue modal, compilation…).
- **Undo** : spawn/suppression passent par les modules d'édition de l'éditeur (historique natif,
  remapping d'IDs à l'undo) ; transforms/propriétés via `Undo.RecordAction`. `flax_undo`/`flax_redo`
  manipulent la même pile que l'éditeur.
- **Hot-reload** : `flax_compile_scripts` déclenche la compilation Flax et attend la fin ; le pont
  survit aux rechargements de scripts (réinstallation automatique du handler de logs et du serveur HTTP).
- **Opérations async** : import d'assets et captures attendent la fin côté pont sans bloquer le main thread ;
  le build de jeu est lancé puis suivi via `flax_build_status`.
- **Logs** : le plugin enveloppe le `ILogHandler` du moteur et conserve un tampon circulaire de 2000 entrées.

## Sécurité

- Le pont n'écoute que sur **127.0.0.1** (aucune exposition réseau).
- `FLAX_MCP_TOKEN` (même valeur côté plugin et serveur) active une authentification par jeton.
- `flax_execute_csharp` et `flax_set_property` exécutent du code arbitraire dans l'éditeur : à réserver
  aux clients de confiance, comme tout outil MCP de contrôle d'application. Les éditions via les outils
  spécialisés acteurs/composants sont undoables ; les écritures génériques ne le sont pas.

## Dépannage

| Symptôme | Cause / solution |
|---|---|
| `Cannot reach the Flax Editor bridge` | Éditeur fermé, projet sans plugin, ou plugin non chargé. Vérifiez la log `[FlaxMCP]` et le bouton MCP. |
| Port différent de 8765 | Port occupé → le plugin prend 8766+ ; définissez `FLAX_PROJECT` (découverte via `Cache/flax-mcp.json`) ou `FLAX_MCP_PORT`. |
| `Timeout … main thread` | Dialogue modal ouvert dans l'éditeur, ou compilation en cours. Fermez le dialogue / réessayez. |
| Le plugin ne compile pas à l'ouverture | Vérifiez le SDK .NET requis par Flax ; relancez `install-plugin.mjs --build --force`. |
| DLL verrouillées à la réinstallation | Fermez l'éditeur avant `--force` (les assemblies chargées sont verrouillées). |
| `flax_call_method` échoue sur ref/out | Utilisez `flax_execute_csharp`. |

## Développement

- Plugin : modifiez `editor-plugin/FlaxMCP/Source/**`, puis
  `node scripts/install-plugin.mjs --project <projet> --build --force` (éditeur fermé), ou laissez
  l'éditeur recompiler à l'ouverture. Ajoutez une commande : un handler `Func<JObject, object>`
  enregistré dans `McpBridge`, puis un outil dans `mcp-server/src/tools/`.
- Serveur : `npm run build` (tsc strict), `npm run smoke`, `npm run e2e`.
- Le pont expose aussi `GET /ping` et `GET /commands` pour le diagnostic.

## Limitations connues

- `flax_call_method` ne gère pas les paramètres `ref`/`out` (contournement : `flax_execute_csharp`).
- Les éditions génériques (`api.set_property`, code C#) ne sont pas dans l'historique undo.
- Les colliders auto-générés pour les primitifs cylindre/cône sont des approximations capsulaires.
- Un seul éditeur à la fois par port ; plusieurs projets → plusieurs ports (`FLAX_MCP_PORT` par instance).
- `flax_execute_csharp` charge un assembly par exécution (non déchargeable) : usage ponctuel recommandé.
- L'édition de `MaterialInfo` (Domain/BlendMode/ShadingModel…) n'est pas exposée : `Material.SaveSurface`
  est refusé par le moteur dans ce build ; passez par les paramètres et le graphe Visject.
- `Asset.Save()` depuis du script n'écrit pas fiablement sur disque : créez les assets via les proxies de
  contenu (`flax_create_asset`, `flax_material_create_instance`) ou importez des fichiers (`flax_import_asset`).
- `flax_visject_add_node` demande des ids d'archétype (group/type) : découvrez-les via `flax_visject_inspect`
  ou `flax_visject_parameter_archetype` ; pour les paramètres, préférez `flax_visject_add_parameter`.
- Quirks moteur vérifiés et compensés par le plugin : `PrefabManager.CreatePrefab` et `Editor.CreateVisualScript`
  renvoient `false` même en cas de succès (vérification sur disque à la place) ; les assets de scène utilisent
  l'extension `.scene` et les prefabs `.prefab` (conversion automatique depuis `.flax`) ; `KeyboardKeys.Spacebar` est le nom réel
  (`Space` accepté en alias) ; les valeurs de nœuds Visject sont converties vers les types CLR de l'archétype
  (Guid, etc.) ; `Tag` se résout via la liste des tags du projet.

## Licence

MIT (voir `LICENSE`).