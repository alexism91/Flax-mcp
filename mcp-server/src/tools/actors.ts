import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { euler, quat, simpleTool, vec3 } from "./helpers.js";

const actorRef = z.string().describe("Actor GUID, exact name, or hierarchy path (Scene/Parent/Child)");

export function registerActorTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_spawn_actor", "actor.spawn",
    "Spawn an actor in the current scene. Presets: empty, cube, sphere, plane, cylinder, capsule, cone (mesh primitives with auto collider), pointLight, spotLight, directionalLight, camera, sky, skybox, decal, particleEffect, textRender, uiCanvas, audioSource, rigidBody, boxCollider, sphereCollider, capsuleCollider, meshCollider, characterController, environmentProbe, postFxVolume, animatedModel, terrain, foliage, spline, navMesh. Also accepts any actor type name (e.g. FlaxEngine.StaticModel or a game class). Rotation is euler degrees; use orientation for a quaternion.",
    {
      type: z.string().optional().describe("Actor preset or type name (default empty)"),
      name: z.string().optional().describe("Actor name"),
      parent: actorRef.optional().describe("Parent actor"),
      position: vec3.optional().describe("World position (or local if local=true)"),
      rotation: euler.optional().describe("Rotation as euler angles in degrees"),
      orientation: quat.optional().describe("Rotation as quaternion (overrides rotation)"),
      scale: vec3.optional().describe("Scale"),
      local: z.boolean().optional().describe("Interpret transform as local (default false)"),
      collider: z.boolean().optional().describe("Auto-add a collider for mesh primitives (default true)"),
    });

  simpleTool(server, client, "flax_delete_actor", "actor.delete",
    "Delete an actor and its children (undoable through the editor history).",
    { id: actorRef });

  simpleTool(server, client, "flax_get_actor", "actor.get",
    "Get detailed actor state: transforms (world/local), tags, layer, static flags, prefab links, children and scripts.",
    {
      id: actorRef,
      includeBounds: z.boolean().optional().describe("Include world bounding box"),
    });

  simpleTool(server, client, "flax_find_actors", "actor.find",
    "Search actors by name substring, type name, tag and/or active state across loaded scenes.",
    {
      name: z.string().optional().describe("Name substring (case-insensitive)"),
      type: z.string().optional().describe("Actor type short or full name"),
      tag: z.string().optional().describe("Tag name"),
      activeOnly: z.boolean().optional(),
      sceneId: z.string().optional().describe("Restrict to a scene GUID"),
      limit: z.number().int().optional().describe("Max results (default 200)"),
    });

  simpleTool(server, client, "flax_set_actor_transform", "actor.set_transform",
    "Set an actor's position/rotation/scale (undoable). Only provided fields change. Rotation is euler degrees; orientation is a quaternion. local=true edits the local transform.",
    {
      id: actorRef,
      position: vec3.optional(),
      rotation: euler.optional(),
      orientation: quat.optional(),
      scale: vec3.optional(),
      local: z.boolean().optional(),
    });

  simpleTool(server, client, "flax_rename_actor", "actor.rename",
    "Rename an actor (undoable).",
    { id: actorRef, name: z.string() });

  simpleTool(server, client, "flax_reparent_actor", "actor.reparent",
    "Move an actor under a new parent (undoable). Omit parent to detach to scene root.",
    {
      id: actorRef,
      parent: actorRef.optional(),
      worldPositionStays: z.boolean().optional().describe("Keep world position (default true)"),
    });

  simpleTool(server, client, "flax_duplicate_actor", "actor.duplicate",
    "Duplicate an actor (with children) next to the original.",
    { id: actorRef, name: z.string().optional().describe("Name for the copy") });

  simpleTool(server, client, "flax_set_actor_active", "actor.set_active",
    "Enable/disable an actor (undoable).",
    { id: actorRef, active: z.boolean() });

  simpleTool(server, client, "flax_set_actor_property", "actor.set_property",
    "Set any public property of an actor by name via reflection (undoable). Values: numbers, strings, booleans, enum names, {x,y,z} vectors, {r,g,b,a} colors, asset paths/GUIDs for asset references. Use flax_get_actor_property without 'property' to list properties.",
    {
      id: actorRef,
      property: z.string(),
      value: z.any().describe("JSON value converted to the property type"),
    });

  simpleTool(server, client, "flax_get_actor_property", "actor.get_property",
    "Read an actor property, or list all public properties (with optional values) when 'property' is omitted.",
    {
      id: actorRef,
      property: z.string().optional(),
      includeValues: z.boolean().optional(),
    });

  simpleTool(server, client, "flax_look_at", "actor.look_at",
    "Rotate an actor to look at a world position (undoable).",
    { id: actorRef, target: vec3 });

  simpleTool(server, client, "flax_focus_actor", "actor.focus",
    "Frame an actor in the editor viewport camera.",
    { id: actorRef });

  simpleTool(server, client, "flax_select_actor", "actor.select",
    "Select an actor in the editor (properties panel, gizmos).",
    { id: actorRef, additive: z.boolean().optional() });

  simpleTool(server, client, "flax_get_selection", "actor.get_selection",
    "Get the actors currently selected in the editor.",
    {});

  simpleTool(server, client, "flax_add_script", "actor.add_script",
    "Attach a C# script component to an actor. The script type must exist and be compiled (see flax_create_script / flax_compile_scripts). Optionally set its public properties.",
    {
      id: actorRef,
      script: z.string().describe("Script type name (e.g. FreeCamera or Game.MyScript)"),
      properties: z.record(z.any()).optional().describe("Property name → JSON value map"),
    });

  simpleTool(server, client, "flax_remove_script", "actor.remove_script",
    "Remove a script component from an actor (by script GUID or type name).",
    {
      id: actorRef,
      scriptId: z.string().optional().describe("Script instance GUID"),
      script: z.string().optional().describe("Script type name"),
    });

  simpleTool(server, client, "flax_spawn_prefab", "actor.spawn_prefab",
    "Spawn a prefab instance from a prefab asset (path or GUID).",
    {
      prefab: z.string().describe("Prefab asset path or GUID"),
      name: z.string().optional(),
      parent: actorRef.optional(),
      position: vec3.optional(),
      rotation: euler.optional(),
      orientation: quat.optional(),
      scale: vec3.optional(),
    });

  simpleTool(server, client, "flax_create_prefab", "actor.create_prefab",
    "Create a prefab asset from an actor. Flax prefabs use the .prefab extension (a .flax suffix is converted automatically). Path example: Content/Prefabs/MyPrefab.prefab",
    {
      id: actorRef,
      path: z.string().describe("Output prefab asset path"),
      autoLink: z.boolean().optional().describe("Link the actor to the new prefab (default true)"),
    });

  simpleTool(server, client, "flax_apply_prefab", "actor.apply_prefab",
    "Apply all overrides of a prefab instance back to its prefab asset.",
    { id: actorRef });

  simpleTool(server, client, "flax_break_prefab_link", "actor.break_prefab_link",
    "Break the link between a prefab instance and its prefab asset.",
    { id: actorRef });
}