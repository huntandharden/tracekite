# TraceKite troubleshooting catalog

[Türkçe](README.md) · [Home](../README.en.md)

| Source | Coverage |
| --- | --- |
| [Vendor catalog](troubleshooting.json) | 74 entries, including 24 Gaia Clish queries. The source version identifies the published vendor guide. |
| [Workbook-derived catalog](workbook-commands.json) | 664 entries from 26 sheets. Records retain sheet and cell provenance and the contributor’s reported testing through R81. The embedded whitelist permits 12 Clish and 54 Expert queries. |
| [Performance catalog](max-power.json) | 152 Turkish entries derived from Timothy C. Hall’s 2015 edition of *Max Power: Check Point Firewall Performance Optimization*. Covers all ten chapters and cross-references six vetted read-only queries. |
| [CheckMates cases](checkmates.json) | Ten bundled community cases. [Revision 2](guide-packs/TraceKite-Rehberler-r2.json) contains 12 cases and can be imported through **Choose Guide Pack**. |

The performance material covers baselines, NIC and Layer 2 issues, routes and ARP, system and cluster metrics, CoreXL, SecureXL, VPN MTU, connection templates, Multi-Queue, affinity, and post-change measurement. Historical R77 tuning values are labeled as historical context. Fit each procedure to the device role, release, topology, and Jumbo Hotfix.

Each source entry carries provenance. Historical guidance, change evaluation, and commands for adjacent devices are reference material. Direct execution follows the permitted read-only command mappings. The user guide describes how to run checks and export evidence. [User guide](../docs/user-guide.en.md)
