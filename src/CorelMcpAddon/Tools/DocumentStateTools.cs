using CorelMcp.Json;
using CorelMcp.Corel;

namespace CorelMcp.Tools
{
    /// <summary>
    /// One read-only call that answers the questions an agent asks before drawing: what document is
    /// open, in which unit, which page and layer are active, and what is already on that layer.
    /// Replaces the get_document_info + list_layers + list_shapes chain.
    /// </summary>
    public static class DocumentStateTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "get_document_state",
                "Get the active document in one call: unit, pages, the active page's layers (with the " +
                "active one) and the active layer's shapes. Use it instead of chaining " +
                "get_document_info, list_layers and list_shapes.",
                Schema.Object(new JsonObject
                {
                    ["includeShapes"] = Schema.Bool(
                        "Include the active layer's shapes. Default true."),
                    ["shapeLimit"] = Schema.Integer(
                        "Maximum active-layer shapes to return. Default 200, maximum 1000.")
                }),
                args =>
                {
                    var includeShapes = ToolArgs.Bool(args, "includeShapes", true);
                    var shapeLimit = ToolArgs.Int(args, "shapeLimit", 200);
                    if (shapeLimit < 1 || shapeLimit > 1000)
                        throw new ToolArgumentException("'shapeLimit' must be between 1 and 1000.");

                    return CorelBridge.Run<JsonValue>(() => Build(includeShapes, shapeLimit));
                });
        }

        private static JsonValue Build(bool includeShapes, int shapeLimit)
        {
            var document = DocumentTools.RequireActiveDocument();
            var page = document.ActivePage;
            var activeLayer = document.ActiveLayer;
            var activeLayerName = activeLayer == null ? null : CorelJson.Safe(() => activeLayer.Name);
            var activePageIndex = page == null ? -1 : (CorelJson.SafeInt(() => page.Index) ?? -1);

            var pages = new JsonArray();
            int pageCount = document.Pages.Count;
            for (var i = 1; i <= pageCount; i++)
            {
                var json = CorelJson.PageToJson(document.Pages[i]);
                json["active"] = i == activePageIndex;
                pages.Add(json);
            }

            var layers = new JsonArray();
            var activeLayerIndex = -1;
            if (page != null)
            {
                var collection = page.Layers;
                for (var i = 1; i <= collection.Count; i++)
                {
                    int layerShapeCount;
                    var json = CorelJson.LayerToJson(collection[i], i, activeLayerName, out layerShapeCount);
                    if (ToolArgs.Bool(json, "active", false)) activeLayerIndex = i;
                    layers.Add(json);
                }
            }

            JsonValue activePageJson;
            if (page == null)
            {
                activePageJson = JsonValue.Null;
            }
            else
            {
                var json = CorelJson.PageToJson(page);
                json["active"] = true;
                activePageJson = json;
            }

            JsonValue activeLayerJson;
            if (activeLayer == null)
            {
                activeLayerJson = JsonValue.Null;
            }
            else
            {
                activeLayerJson = new JsonObject
                {
                    ["name"] = activeLayerName,
                    ["index"] = activeLayerIndex
                };
            }

            var shapes = new JsonArray();
            int shapeTotal = 0;
            if (activeLayer != null)
            {
                if (includeShapes)
                    shapes = CorelJson.ShapesToJson(activeLayer.Shapes, shapeLimit, out shapeTotal);
                else
                    shapeTotal = CorelJson.SafeInt(() => activeLayer.Shapes.Count) ?? 0;
            }

            return new JsonObject
            {
                ["document"] = CorelJson.DocumentToJson(document, true),
                ["activePage"] = activePageJson,
                ["pages"] = pages,
                ["activeLayer"] = activeLayerJson,
                ["layers"] = layers,
                ["shapeCount"] = shapeTotal,
                ["shapeLimit"] = shapeLimit,
                ["shapesTruncated"] = includeShapes && shapeTotal > shapeLimit,
                ["shapes"] = shapes
            };
        }
    }
}
