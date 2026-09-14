// Read-only Venus OS MQTT discovery. Subscribes to N/#, sends R/<portal>/keepalive
// (a read request that triggers a full republish), and dumps topic -> value.
// Never publishes to W/ topics.
const mqtt = require('mqtt');
const fs = require('fs');

const HOST = 'mqtt://192.168.10.100:1883';
const COLLECT_MS = 25000;
const topics = {};
let portalId = null;
let keepaliveTimer = null;

const client = mqtt.connect(HOST, { clientId: 'rv-monitor-discovery-' + Date.now(), connectTimeout: 8000 });

client.on('connect', () => {
  console.log('connected');
  client.subscribe('N/#');
  setTimeout(finish, COLLECT_MS);
});

client.on('message', (topic, payload) => {
  const parts = topic.split('/');
  if (!portalId && parts[0] === 'N' && parts[1]) {
    portalId = parts[1];
    console.log('portalId', portalId);
    const ka = () => client.publish(`R/${portalId}/keepalive`, '');
    ka();
    keepaliveTimer = setInterval(ka, 10000);
  }
  let v = payload.toString();
  try { v = JSON.parse(v); if (v && typeof v === 'object' && 'value' in v) v = v.value; } catch { /* raw */ }
  topics[topic] = v;
});

client.on('error', (e) => { console.error('error', e.message); process.exit(1); });

function finish() {
  clearInterval(keepaliveTimer);
  const sorted = Object.fromEntries(Object.keys(topics).sort().map((k) => [k, topics[k]]));
  fs.writeFileSync(__dirname + '/topics.json', JSON.stringify({ portalId, count: Object.keys(sorted).length, topics: sorted }, null, 1));
  const services = {};
  for (const t of Object.keys(sorted)) {
    const p = t.split('/');
    const key = `${p[2]}/${p[3]}`;
    services[key] = (services[key] || 0) + 1;
  }
  console.log('topic count', Object.keys(sorted).length);
  console.log(JSON.stringify(services, null, 1));
  client.end(true, () => process.exit(0));
}
