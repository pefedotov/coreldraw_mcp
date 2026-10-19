# Tool reference — the rules and traps behind the signatures

Signatures live in `tool-catalog.md`: every tool, with the arguments a call must carry and the ones
it may carry. Nothing is repeated here — this file records only the behaviour that decides whether
the result is right: selector precedence, overloaded arguments, object paths, the traps. The
ultimate source of truth is `tools/list` on the running server. Coordinates are document units, Y up
from the page's bottom-left.

## Selector rules worth knowing

- **Precedence**: `index` wins; otherwise `name`/`type`/`all` are applied inside the container named
  by `group`, else by `layer`, else in the active layer; with none of those the tool uses the current
  CorelDRAW selection.
- **`layer` and `group` do not select on their own.** They narrow where a `name`/`type`/`all` filter
  looks. `{"group": "Logo"}` alone falls back to the current selection — pass `all: true` for "every
  object in that group".
- **Four tools take only `index` or `name`**: `get_shape_info`, `set_shape_position`, `delete_shape`
  and `convert_text_to_curves` address the active layer directly and reject `type`/`all`.
- **`index` is overloaded in `set_fill_pattern` and `set_fill_postscript`**: those two read `index`
  as the pattern/PostScript entry number, while the selector reads the same key as the shape index.
  `{"index": 3}` therefore means *shape 3 **and** entry 3*. Use the `name` form of the fill
  (`pattern`, `name`) and select the shape another way (`name`, or a selection) — or accept that the
  two numbers coincide.
- `convert_to_symbol` takes the **new symbol's** name in `name`, so `name` cannot also pick the
  shape there; select first.
- `rotate_shape` honours `centerX`/`centerY` only when **both** are given; one alone is ignored and
  the rotation happens around the page origin (0, 0). Same shape of trap in `extrude_shape`
  (`vpX`/`vpY`) and `distort_shape` (`originX`/`originY`).

## Object paths

A path looks like `Layer / Group / Object`; an unnamed object is addressed by its position as `[3]`.
`list_objects` + `set_object_name` are the only way to reach a shape **inside** a group: `list_shapes`
and the selector see the top level of a layer only. Groups nest up to 6 levels, deeper ones are marked
`truncated`. Naming an object (`set_object_name`) is also what makes later calls survivable — a name
does not shift when shapes are inserted, an index does.

## Dimension labels

**The label comes out in millimetres whatever the document unit is.** The tool asks CorelDRAW for
the document's unit, but 27.x ignores it for the text it generates (and normalises
`Dimension.Linear.Units` back to mm), so a two-inch line is labelled `50,80 мм`. Say the unit out
loud, or pass `suffix` to correct it. Angular dimensions need three points (centre, first, second);
a linear one needs exactly two.

## Composition and effects

- Boolean tools (`combine_shapes`, `break_apart_shapes`, `weld_shapes`, `trim_shapes`,
  `intersect_shapes`) and the group tools take **no arguments**: they act on the current selection.
  `select_shapes` first, confirm with `get_selection`.
- `fillet_shape`, `chamfer_shape` and `scallop_shape` only work on **curves** — convert a rectangle
  or a text object to curves before rounding its corners.
- `drop_shadow` inserts a **group**, which shifts every index below it: re-read `list_shapes`.
- `clear_effect` undoes one named effect, `flatten_effects` bakes every effect into curves, and
  `separate_shape` splits a shape from its effect.

## Layers and guides

**`editable: true` removes the lock, `editable: false` sets it** in `set_layer` — the flag says what
the layer should become, not what it is.

Guides are per document; CorelDRAW keeps its guides layer with an empty shape list, so
`list_guides` reads them from the document's shape list instead.

## Server

`server_status` reports the add-on build actually running as `version` — quote it in a bug report.
`server_log` returns the recent calls with arguments and timings: `lines` accepts 1–500, default 50.
