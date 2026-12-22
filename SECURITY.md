# Security

## Report a vulnerability

Report it in private, with **Report a vulnerability** under this repository's *Security* tab. Please
don't open a public issue for it. Say which version you use, what an attacker gains and the
shortest way to reproduce it.

Only the latest version gets fixes until 1.0.

## What the profiler protects

It is a development tool that sees every query of your app, so its panel is worth protecting even
on your own machine. A way around any of these is a vulnerability:

- Outside Development it records nothing and maps no routes.
- The panel and its API answer only this machine: other addresses, other host names and proxied
  requests get a 404, and pages from other sites a 403.
- Parameter values, text literals and SQL comments stay hidden unless EF Core itself may log them,
  with `EnableSensitiveDataLogging()`. Query strings are never recorded.
- The panel cannot send SQL of its own. It can only ask about a query the app already ran.
- `EXPLAIN ANALYZE` runs only with `MeasurePlans` on, and only for reads, in a read-only
  transaction that is rolled back.
- Profiles from another process need `ReceiverKey`, and never come from a browser.

What it does not protect against: other programs running as you on the same machine, which can read
the panel as you can; and an app that runs as Development where others can reach it, which exposes
much more than this.

The README's *Safety* section has the details.
