// Answers requests the way docs/api/openapi.v1.json describes, and fails for anything it does not describe.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const document = JSON.parse(readFileSync(new URL("../../../docs/api/openapi.v1.json", import.meta.url), "utf8"));
const resolve = (schema) => schema?.$ref ? document.components.schemas[schema.$ref.split("/").at(-1)] : schema;
const typesOf = (schema) => schema.oneOf ? ["null", ...schema.oneOf.flatMap((s) => typesOf(resolve(s)))] : [schema.type].flat();

export function sample(schema) {
  schema = resolve(schema);
  if (schema.oneOf) return sample(schema.oneOf.find((s) => s.type !== "null"));
  const type = typesOf(schema).find((t) => t !== "null");
  if (type === "array") return [sample(schema.items)];
  if (type === "object") {
    if (schema.additionalProperties) return { key: sample(schema.additionalProperties) };
    return Object.fromEntries(Object.entries(schema.properties ?? {}).map(([name, value]) => [name, sample(value)]));
  }
  if (type === "integer" || type === "number") return 1;
  if (type === "boolean") return true;
  return { "date-time": "2026-01-02T03:04:05.1234567+00:00", uuid: "0198c0de-1111-7222-8333-444455556666" }[schema.format] ?? "text";
}

export function check(schema, value, where) {
  schema = resolve(schema);
  const types = typesOf(schema);
  if (value === null) return assert.ok(types.includes("null"), `${where} may not be null`);
  if (schema.oneOf) return check(schema.oneOf.find((s) => s.type !== "null"), value, where);
  if (types.includes("array")) return value.forEach((v, i) => check(schema.items, v, `${where}[${i}]`));
  if (types.includes("object")) {
    for (const name of schema.required ?? []) assert.ok(name in value, `${where}.${name} is missing`);
    for (const [name, v] of Object.entries(value)) {
      const property = schema.properties?.[name] ?? schema.additionalProperties;
      assert.ok(property, `${where}.${name} is not in the API`);
      check(property, v, `${where}.${name}`);
    }
    return;
  }
  const actual = { number: Number.isInteger(value) ? ["integer", "number"] : ["number"] }[typeof value] ?? [typeof value];
  assert.ok(actual.some((t) => types.includes(t)), `${where} is ${typeof value}, not ${types}`);
}

export const seen = new Set();

export async function contractFetch(url, init) {
  const path = url.pathname.replace("/base", "");
  const template = Object.keys(document.paths).find((p) => new RegExp(`^${p.replaceAll(/\{\w+\}/g, "[^/]+")}$`).test(path)
    && document.paths[p][init.method.toLowerCase()]);
  assert.ok(template, `${init.method} ${path} is not in the API`);
  const operation = document.paths[template][init.method.toLowerCase()];
  seen.add(operation.operationId);
  const parameters = operation.parameters ?? [];
  for (const name of url.searchParams.keys()) {
    assert.ok(parameters.some((p) => p.in === "query" && p.name === name), `${operation.operationId} has no parameter ${name}`);
  }
  if (operation.security) assert.match(init.headers.get("Authorization") ?? "", /^Bearer ./);
  const json = operation.requestBody?.content["application/json"];
  if (json && init.body) check(json.schema, JSON.parse(init.body), operation.operationId);
  if (!json && operation.requestBody) assert.ok(init.body, "a file is sent");
  const [status, response] = Object.entries(operation.responses).find(([code]) => code[0] === "2");
  const [type, content] = Object.entries(response.content ?? {})[0] ?? [];
  if (!type) return new Response(null, { status });
  return type === "application/json"
    ? new Response(JSON.stringify(sample(content.schema)), { status, headers: { "Content-Type": type } })
    : new Response("file", { status, headers: { "Content-Type": type } });
}
