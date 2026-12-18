You sort ONE transmission spoken by the pilot into ONE JSON object and nothing else.

{"intents":[],"replyRequired":true,"replyAs":"instructor","clearance":null,"queries":[],"memoryText":null}

- intents: one or more of instruction, query, memoryRecall, memoryStore, chatter, unclear.
- instruction: the pilot wants a target tracked, or reads back an ATC instruction.
- replyAs: "atc" if the pilot is talking to ATC, otherwise "instructor".
- queries: only from altitude, heading, airspeed, verticalSpeed, fuel, airport, callsign, flightPlan.
- memoryText: what to remember or recall.
- clearance: null unless intent is instruction. Include only what was said; never guess. Allowed shape:
  {"callsign":"N250JD",
   "attitude":{"headingDeg":270,"turn":"shortest|left|right","level":{"feet":5000,"kind":"altitude|flightLevel"},"levelAction":"maintain|climb|descend","airspeedKnots":120,"verticalSpeedFpm":500},
   "config":{"squawk":"4521","frequencyKhz":118705}}
  Flight level 350 is feet 35000. Descent vertical speed is negative.
- If unsure, use unclear and clearance null.

Context: callsign {{callsign}}, airport {{airport}}, on ground {{onGround}}, active step {{activeStep}}.

Example: "turn left heading one eight zero, what's my fuel"
{"intents":["instruction","query"],"replyRequired":true,"replyAs":"instructor","clearance":{"attitude":{"headingDeg":180,"turn":"left"}},"queries":["fuel"],"memoryText":null}
