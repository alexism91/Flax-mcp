import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

const actorRef = z.string().describe("Actor GUID, exact name, or hierarchy path");
const componentRef = z.string().describe("Component reference: 'actor' for the actor itself, a child actor/script GUID, or a type name (e.g. BoxCollider, StaticModel, FreeCamera)");

export function registerComponentTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_list_components", "component.list",
    "List an actor's components: child actors (models, colliders, lights...) and attached scripts, with ids and types.",
    { actorId: actorRef });

  simpleTool(server, client, "flax_add_component", "component.add",
    "Add a component to an actor: any Actor-derived type becomes a child actor (StaticModel, BoxCollider, PointLight, RigidBody...), any Script-derived type becomes a script component. Optionally set properties.",
    {
      actorId: actorRef,
      type: z.string().describe("Actor or Script type name"),
      properties: z.record(z.any()).optional(),
    });

  simpleTool(server, client, "flax_remove_component", "component.remove",
    "Remove a child actor component or script from an actor.",
    { actorId: actorRef, component: componentRef });

  simpleTool(server, client, "flax_set_component_property", "component.set_property",
    "Set a public property on a component (child actor or script) by reflection (undoable). Use flax_get_component_property to discover properties.",
    {
      actorId: actorRef,
      component: componentRef,
      property: z.string(),
      value: z.any(),
    });

  simpleTool(server, client, "flax_get_component_property", "component.get_property",
    "Read a component property, or list all public properties when 'property' is omitted. Component defaults to the actor itself.",
    {
      actorId: actorRef,
      component: componentRef.optional(),
      property: z.string().optional(),
      includeValues: z.boolean().optional(),
    });
}