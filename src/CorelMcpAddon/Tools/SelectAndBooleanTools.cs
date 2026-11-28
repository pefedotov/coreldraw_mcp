using System;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Selection tools.</summary>
    public static class SelectTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "select_shapes",
                "Select shapes in CorelDRAW so that the user sees them highlighted. Most tools no " +
                "longer need a prior selection: they take the same selector, including 'indices'. " +
                "Give 'indices' to select several specific shapes at once, or index / name / type, " +
                "or all=true for the whole active layer.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shapes = ShapeTarget.ResolveForSelection(args);
                    var range = CorelBridge.Application.CreateShapeRange();
                    foreach (var shape in shapes) range.Add(shape);
                    range.CreateSelection();
                    return new JsonObject { ["selected"] = shapes.Count };
                }));

            registry.Define(
                "clear_selection",
                "Deselect everything in the document. Tools that take no shape selector then have nothing to act on until something is selected again.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    DocumentTools.RequireActiveDocument().ClearSelection();
                    return new JsonObject { ["selected"] = 0 };
                }));

            registry.Define(
                "get_selection",
                "List the shapes currently selected in CorelDRAW.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var range = DocumentTools.RequireActiveDocument().SelectionRange;
                    var array = new JsonArray();
                    if (range != null && range.Count > 0)
                    {
                        for (var i = 1; i <= range.Count; i++)
                        {
                            corel.Shape shape = null;
                            try { shape = range[i]; } catch { }
                            if (shape != null) array.Add(CorelJson.ShapeToJson(shape, i));
                        }
                    }
                    return new JsonObject { ["count"] = array.Count, ["shapes"] = array };
                }));
        }

    }

    /// <summary>Boolean / shaping operations on the current selection.</summary>
    public static class BooleanTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "combine_shapes",
                "Combine two or more shapes into a single curve. Use the selector, including " +
                "'indices', or select the shapes in CorelDRAW first.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shapes = SelectionOrIndices(args);
                    ShapeTarget.ToRange(shapes).Combine();
                    return new JsonObject { ["combined"] = shapes.Count };
                }));

            registry.Define(
                "break_apart_shapes",
                "Break two or more shapes apart into their sub-paths. Use the selector, including " +
                "'indices', or select the shapes in CorelDRAW first.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shapes = SelectionOrIndices(args);
                    ShapeTarget.ToRange(shapes).BreakApart();
                    return new JsonObject { ["brokenApart"] = shapes.Count };
                }));

            registry.Define(
                "weld_shapes",
                "Weld two or more shapes together (the first shape receives the rest). Use the " +
                "selector, including 'indices', or select the shapes in CorelDRAW first.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                    WeldLike(args, "weld", (source, target) => source.Weld(target, false, false))));

            registry.Define(
                "trim_shapes",
                "Trim two or more shapes (the first shape trims the rest). Use the selector, " +
                "including 'indices', or select the shapes in CorelDRAW first.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                    WeldLike(args, "trim", (source, target) => source.Trim(target, false, false))));

            registry.Define(
                "intersect_shapes",
                "Keep only the intersection of two or more shapes. Use the selector, including " +
                "'indices', or select the shapes in CorelDRAW first.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                    WeldLike(args, "intersect", (source, target) => source.Intersect(target, false, false))));

            registry.Define(
                "fillet_shape",
                "Round the corners (nodes) of the selected curves.",
                Schema.WithTarget(("radius", Schema.Number("Corner radius in document units."))),
                args =>
                {
                    var radius = ToolArgs.Number(args, "radius");
                    if (radius <= 0) throw new ToolArgumentException("'radius' must be positive.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.Fillet(radius, true)));
                });

            registry.Define(
                "chamfer_shape",
                "Chamfer (cut) the corners of the selected curves.",
                Schema.WithTarget(
                    ("distanceA", Schema.Number("Chamfer distance along the first edge, in document units.")),
                    ("distanceB", Schema.Number("Chamfer distance B. Defaults to A."))),
                args =>
                {
                    var a = ToolArgs.Number(args, "distanceA");
                    var b = ToolArgs.Number(args, "distanceB", a);
                    if (a <= 0 || b <= 0) throw new ToolArgumentException("Chamfer distances must be positive.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.Chamfer(a, b, true)));
                });

            registry.Define(
                "scallop_shape",
                "Scallop the corners of the selected curves.",
                Schema.WithTarget(("radius", Schema.Number("Scallop radius in document units."))),
                args =>
                {
                    var radius = ToolArgs.Number(args, "radius");
                    if (radius <= 0) throw new ToolArgumentException("'radius' must be positive.");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shapes = ShapeTarget.ResolveForSelection(args);
                        ShapeTarget.ToRange(shapes).Scallop(radius, true);
                        return new JsonObject { ["scalloped"] = shapes.Count };
                    });
                });
        }

        private static System.Collections.Generic.List<corel.Shape> SelectionOrIndices(JsonObject args)
        {
            var shapes = ShapeTarget.ResolveForSelection(args);
            if (shapes.Count < 2)
                throw new ToolArgumentException(
                    "Select at least two shapes first, or pass 'indices' with at least two entries.");
            return shapes;
        }

        private static JsonValue WeldLike(JsonObject args, string name, System.Func<corel.Shape, corel.Shape, corel.Shape> operation)
        {
            var shapes = SelectionOrIndices(args);
            var source = shapes[0];
            for (var i = 1; i < shapes.Count; i++) source = operation(source, shapes[i]);
            return new JsonObject { ["operation"] = name, ["shapes"] = shapes.Count };
        }
    }
}
