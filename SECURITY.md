# Security

Please report a vulnerability privately: **Security → Report a vulnerability** on the GitHub page of this repository. Do not open a public issue for it.

Only the newest version gets fixes.

## What to know when you use this library

- The printers have no login: everybody in the same network can print on them and read their state. The library cannot change that. Decide in your application who may print, and restrict access in the network if it matters.
- `PrinterAddress` takes any IP address. If users of your application can enter it, limit it to your own network, so that your server cannot be pointed at other hosts.
- SNMP v1 with the community `public` is not encrypted. Only the state of the printer is read, nothing is changed.
