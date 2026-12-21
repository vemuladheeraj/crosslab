// Writes the types of the TypeScript and Python SDKs from docs/api/openapi.v1.json, and Python's blocking client
// from its async one.   node sdk/generate.mjs          writes the files
//                       node sdk/generate.mjs --check  fails if they are out of date
import { readFileSync, writeFileSync, existsSync } from "node:fs";
import { fileURLToPath } from "node:url";

const at = (path) => fileURLToPath(new URL(path, import.meta.url));
const document = JSON.parse(readFileSync(at("../docs/api/openapi.v1.json"), "utf8"));
const skipped = new Set(["Stream", "IFormFile", "ProblemDetails", "HttpValidationProblemDetails"]);
const schemas = Object.entries(document.components.schemas).filter(([name]) => !skipped.has(name));
const nameOf = (schema) => schema.replace(/Dto$/, "");
const names = new Set(schemas.map(([name]) => nameOf(name)));
if (names.size !== schemas.length) throw new Error("Two schemas have the same name without 'Dto'.");

const header = "Generated from docs/api/openapi.v1.json by sdk/generate.mjs. Do not edit.";
const refOf = (schema) => nameOf(schema.$ref.split("/").at(-1));

/** Splits "T or null" into the type and whether null is allowed. */
function split(schema) {
  if (schema.oneOf) return [schema.oneOf.find((s) => s.type !== "null"), true];
  if (Array.isArray(schema.type)) {
    const rest = schema.type.filter((t) => t !== "null");
    return [{ ...schema, type: rest[0] }, rest.length < schema.type.length];
  }
  return [schema, false];
}

const cleanText = (text) => text.replaceAll("*/", "* /").replaceAll(/\s+/g, " ").trim();

function wrap(text, width) {
  const lines = [""];
  for (const word of cleanText(text).split(" ")) {
    if (lines.at(-1).length + word.length + 1 > width && lines.at(-1)) lines.push("");
    lines[lines.length - 1] += (lines.at(-1) ? " " : "") + word;
  }
  return lines;
}

// ---- TypeScript ------------------------------------------------------------------------------------------------

function tsType(schema) {
  const [type, nullable] = split(schema);
  let text;
  if (type.$ref) text = refOf(type);
  else if (type.type === "array") text = `${tsType(type.items)}[]`;
  else if (type.type === "object") text = type.additionalProperties ? `Record<string, ${tsType(type.additionalProperties)}>` : "Record<string, unknown>";
  else text = { string: "string", integer: "number", number: "number", boolean: "boolean" }[type.type] ?? "unknown";
  return nullable ? `${text} | null` : text;
}

function tsDoc(text, indent) {
  if (!text) return "";
  const lines = wrap(text, 110 - indent.length);
  return lines.length === 1 ? `${indent}/** ${lines[0]} */\n` : `${indent}/**\n${lines.map((l) => `${indent} * ${l}\n`).join("")}${indent} */\n`;
}

const typescript = `// ${header}\n// Times are ISO 8601 strings, ids are UUIDs.\n\n` + schemas.map(([name, schema]) =>
  tsDoc(schema.description, "") + `export interface ${nameOf(name)} {\n`
  + Object.entries(schema.properties ?? {}).map(([property, value]) =>
    tsDoc(value.description, "  ") + `  ${property}${schema.required?.includes(property) ? "" : "?"}: ${tsType(value)};\n`).join("")
  + "}\n").join("\n");

// ---- Python ----------------------------------------------------------------------------------------------------

const snake = (name) => name.replaceAll(/([a-z0-9])([A-Z])/g, "$1_$2").toLowerCase();

function pyType(schema) {
  const [type, nullable] = split(schema);
  let text;
  if (type.$ref) text = refOf(type);
  else if (type.type === "array") text = `list[${pyType(type.items)}]`;
  else if (type.type === "object") text = `dict[str, ${type.additionalProperties ? pyType(type.additionalProperties) : "Any"}]`;
  else if (type.format === "date-time") text = "datetime";
  else text = { string: "str", integer: "int", number: "float", boolean: "bool" }[type.type] ?? "Any";
  return nullable ? `${text} | None` : text;
}

const pyDefault = (schema) => typeof schema.default === "boolean" ? (schema.default ? "True" : "False")
  : schema.default === undefined ? "None" : JSON.stringify(schema.default);

function pyClass([name, schema]) {
  const fields = Object.entries(schema.properties ?? {});
  const required = fields.filter(([p]) => schema.required?.includes(p));
  const optional = fields.filter(([p]) => !schema.required?.includes(p));
  const lines = [`@dataclass(slots=True)`, `class ${nameOf(name)}:`];
  if (schema.description) {
    const text = wrap(schema.description.replaceAll("\\", "/"), 108);
    lines.push(text.length === 1 ? `    """${text[0]}"""` : `    """${text.join("\n    ")}\n    """`, "");
  }
  const comment = (value) => value.description ? wrap(value.description, 106).map((l) => `    # ${l}`) : [];
  for (const [p, value] of required) lines.push(...comment(value), `    ${snake(p)}: ${pyType(value)}`);
  for (const [p, value] of optional) {
    const type = pyType(value);
    const fallback = pyDefault(value);
    lines.push(...comment(value), `    ${snake(p)}: ${fallback === "None" && !type.endsWith("| None") ? `${type} | None` : type} = ${fallback}`);
  }
  if (fields.length === 0) lines.push("    pass");
  return lines.join("\n");
}

const models = `# ${header}\n"""What the CrossLab API sends and receives. Times are aware datetimes, ids are strings."""\n\n`
  + "from __future__ import annotations\n\nfrom dataclasses import dataclass\nfrom datetime import datetime\n\n"
  + `__all__ = [\n${[...names].sort().map((n) => `    "${n}",\n`).join("")}]\n\n\n`
  + schemas.map(pyClass).join("\n\n\n") + "\n";

const asyncSource = existsSync(at("python/src/crosslab_client/_async.py")) ? readFileSync(at("python/src/crosslab_client/_async.py"), "utf8") : "";
const sync = `# Generated from _async.py by sdk/generate.mjs. Do not edit.\n` + asyncSource
  .replaceAll("\r\n", "\n")
  .replaceAll(/AsyncCrossLab\b/g, "CrossLab").replaceAll("httpx.AsyncClient", "httpx.Client").replaceAll("AsyncIterator", "Iterator")
  .replaceAll("__aenter__", "__enter__").replaceAll("__aexit__", "__exit__").replaceAll("aclose", "close").replaceAll("aiter_bytes", "iter_bytes").replaceAll("aread()", "read()")
  .replaceAll("The async client. The blocking one in _sync.py is generated from this file.", "The blocking client.")
  .replaceAll("asyncio.Lock()", "threading.Lock()").replaceAll("asyncio.sleep", "time.sleep").replaceAll("import asyncio\n", "import threading\nimport time\n")
  .replaceAll(/\basync (def|with|for) /g, "$1 ").replaceAll(/\bawait /g, "").replaceAll("AsyncRunningSession", "RunningSession")
  .replaceAll("    # sync: ", "    ");

let stale = false;
for (const [path, text] of [
  ["typescript/src/types.ts", typescript], ["python/src/crosslab_client/models.py", models], ["python/src/crosslab_client/_sync.py", sync],
]) {
  const current = existsSync(at(path)) ? readFileSync(at(path), "utf8").replaceAll("\r\n", "\n") : null;
  if (current === text) continue;
  if (process.argv.includes("--check")) {
    console.error(`sdk/${path} is out of date. Run: node sdk/generate.mjs`);
    stale = true;
  } else {
    writeFileSync(at(path), text);
    console.log(`Wrote sdk/${path}`);
  }
}
if (stale) process.exit(1);
