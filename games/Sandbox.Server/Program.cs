// Sandbox dedicated server.
//   sandbox-server keygen --out server.key
//   sandbox-server token --key server.key            (one per player; until the login service in M4)
//   sandbox-server run --key server.key --port 7777  (open UDP 7777 in the firewall)
//   ... run --key server.key --rooms 20              (private rooms with codes instead of one shared zone)
// Clients join with: Sandbox --connect <host>:7777 --token <token>
using Rose.Server;
using Sandbox.Sim;

return ZoneServerCli.Run(args, "sandbox-server", SandboxZone.ProtocolId, PlayerMovement.TickRate, options => SandboxZone.Create(options),
    (options, lobby) => SandboxZone.CreateLobby(options, lobby));
