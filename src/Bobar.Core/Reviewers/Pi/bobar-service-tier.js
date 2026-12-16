// Written by BobarCode (bobar-cli). Sets the provider's service tier on every request.
const tier = process.env.BOBAR_SERVICE_TIER || "";
module.exports = function (pi) {
  pi.on("before_provider_request", (event) => {
    const p = event.payload;
    if (!tier || !p || typeof p !== "object") return undefined;
    if (p.config && typeof p.config === "object" && Array.isArray(p.contents)) return { ...p, config: { ...p.config, serviceTier: tier } };
    return { ...p, service_tier: tier };
  });
};
