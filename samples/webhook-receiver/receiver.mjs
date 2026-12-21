// Receives CrossLab's events and checks that they are genuine. Needs Node.js 20 or newer and no packages.
import { createHmac, timingSafeEqual } from "node:crypto";
import { createServer } from "node:http";

const secret = process.env.CROSSLAB_WEBHOOK_SECRET;
if (!secret) throw new Error("Set CROSSLAB_WEBHOOK_SECRET to the secret that the server uses for this extension.");
const seen = new Set(); // Deliveries are repeated when an answer is lost.

/** True if the sender knows the secret and the message is at most five minutes old. */
export function isGenuine(headers, body, now = Date.now()) {
  const timestamp = headers["x-crosslab-timestamp"] ?? "";
  const given = Buffer.from(headers["x-crosslab-signature"] ?? "");
  const expected = Buffer.from("sha256=" + createHmac("sha256", secret).update(`${timestamp}.${body}`).digest("hex"));
  return given.length === expected.length && timingSafeEqual(given, expected) && Math.abs(now / 1000 - Number(timestamp)) < 300;
}

createServer(async (request, response) => {
  let body = "";
  for await (const part of request) {
    body += part;
    if (body.length > 65_536) return response.writeHead(413).end();
  }
  if (request.method !== "POST" || !isGenuine(request.headers, body)) return response.writeHead(401).end();
  response.writeHead(204).end(); // Answer at once. CrossLab waits only a few seconds.

  const event = JSON.parse(body);
  if (seen.has(event.id)) return;
  seen.add(event.id);
  console.log(event.type, event.data); // Post it to a chat, write it to a file, ...
}).listen(Number(process.env.PORT ?? 8099), () => console.log("Waiting for events"));
