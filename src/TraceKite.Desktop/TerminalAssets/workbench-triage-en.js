'use strict';

// Only display text is localized. Step IDs, queries, and outcome transitions come from the host.
const englishTriage = {
  link: ['A destination is unreachable', 'Check the physical link, selected route, and return path.', {
    interface: ['Check interface status', 'Find the affected physical and logical interfaces. Compare link state and address with the expected values.', [
      ['Interface is up'], ['Interface is down or the address is wrong', 'Check both ends of the link. Record the port, VLAN, and address before making changes.']]],
    route: ['Check the route to the destination', 'Verify the most specific route, outgoing interface, and next hop. Look for unexpected default routes or convergence.', [
      ['Route is missing or points the wrong way', 'Compare the expected next hop with the router. Check static and dynamic routing and the relevant virtual system.'], ['Outbound route is correct']]],
    return: ['Verify the return path', 'Compare both directions of the same flow. Correlate ARP, STP, or ICMP Redirect evidence with the incident time.', [
      ['Return path is different', 'Document both directions with a capture and investigate the asymmetric route.'],
      ['Paths agree or evidence is inconclusive', 'Open the firewall and NAT workflow. You can examine a focused capture in Files and PCAP.']]]
  }],
  slow: ['Device is slow or reaching capacity', 'Separate CPU, worker, and packet processing bottlenecks.', {
    cpu: ['Sample CPU load', 'Check per-core utilization and idle time during the incident. Compare with a normal sample.', [['CPU or a single core is saturated'], ['No obvious CPU pressure']]],
    workers: ['Compare CoreXL worker load', 'Compare concurrent connections and CPU across workers. Distinguish SND and interrupts from workers, and physical from logical cores.', [
      ['One worker or processing path stands out'], ['Worker load is balanced', 'Compare CPView and IRQ counters over the same interval. Inspect the NIC and switch port before changing ring size or affinity.']]],
    path: ['Compare SecureXL processing paths', 'Compare why packets move to the Firewall Path across two samples. Correlate changes with PPS, MTU, active blades, and the incident.', [
      ['Relevant counters rise during the incident', 'Isolate the affected flow. Gather evidence on fragmentation, TLS inspection, and traffic shape before considering policy changes.'],
      ['Counters do not explain it', 'Repeat the same flow from both ends. Check NIC loss, single-flow limits, and adjacent device capacity.']]],
    memory: ['Check memory pressure', 'Distinguish available memory, reclaimable cache, and swap. Compare paging activity with historical samples.', [
      ['Memory pressure persists', 'Record process RSS, active connections, and swap changes for the same interval.'],
      ['No CPU or memory pressure', 'Check for NIC and link loss. Compare latency and loss at both ends with the same test load.']]]
  }],
  loss: ['Packet loss or RX errors', 'Identify the type of loss and the first affected port.', {
    counters: ['Take two interface counter samples', 'Compare RX-ERR, RX-DRP, and RX-OVR on the same port under comparable load.', [
      ['Errors or carrier changes increase', 'Compare the optics or cable, FEC, duplex, and switch port. Record the time and change at both ends.'],
      ['Drops or overruns increase with a stable link'], ['Counters are stable', 'Check both ends again. Investigate asymmetric paths, VLANs, and upstream queues.']]],
    queue: ['Check the queue distribution', 'Compare actual Multi-Queue distribution with SND and IRQ load on supported interfaces. Output varies by release.', [
      ['Load is concentrated on one queue or SND', 'Collect IRQ, driver, and NIC ring counters for the same period. Review supported allocation options against measured latency.'],
      ['Queues do not explain the loss', 'Check trunk and native VLAN matching, RX missed/no-buffer counts, and upstream microbursts.']]]
  }],
  cluster: ['A cluster member is unhealthy or failed over', 'Start with member status, then check critical devices and synchronization.', {
    members: ['Read member status', 'Compare Active, Standby, or Down status with the expected topology. Check the peer member at the same time.', [
      ['A member is in an unexpected state'], ['Roles are correct but the outage persists']]],
    pnotes: ['Read critical devices and PNOTEs', 'Correlate unexpected devices and notes with the failover time. Check the peer for the same event.', [
      ['A PNOTE or device stands out', 'Record the affected subsystem and time. Collect corresponding evidence from the other member.'], ['PNOTEs do not explain the incident']]],
    interfaces: ['Compare cluster interfaces', 'Compare sync, monitored, and expected interfaces. Look for link changes and increasing counters on the same VLAN and port.', [
      ['Interface or sync differs', 'Repeat link and sync counters at both ends. Check VLANs, CCP, and the path between members.'],
      ['Interfaces agree', 'Compare HA statistics, sync losses, and policy at the incident time.']]]
  }],
  policy: ['Traffic stalls at the firewall or NAT', 'Verify installed policy and connection capacity before tracing a single flow.', {
    policy: ['Verify the installed policy', 'Compare the expected policy package, target member, and installation time with the incident.', [
      ['Policy or install time does not match', 'Match the management package with the target gateway and check the latest installation log.'], ['Policy is correct']]],
    connections: ['Summarize the connection table', 'Compare active and peak connections with capacity and traffic over the same interval.', [
      ['Connection table is under pressure', 'Compare new connection rate, memory, and timeout behavior. Identify the load source before considering capacity changes.'], ['No table pressure is evident']]],
    flow: ['Match direction, rule, and NAT for one flow', 'Record time, source, destination, service, and pre- and post-NAT addresses. Check the matching rule and route in each direction.', [
      ['Rule or NAT difference found', 'Document it with a log or capture and review the matching rule and object scope.'],
      ['Matching looks correct', 'Compare two capture points to find where the packet was last seen.']]]
  }],
  vpn: ['VPN tunnel does not establish or is slow', 'Distinguish IKE failures from data, routing, and MTU issues.', {
    ike: ['Check IKE counters', 'Relate errors and retransmissions to the affected peer and time. Verify which peer accounts for changes in the aggregate counters.', [
      ['IKE negotiation errors increase', 'Compare clocks, identity, certificates or proposals, and peer reachability at both ends.'], ['Tunnel is up but traffic is affected']]],
    mtu: ['Check tunnel direction and packet size', 'Compare selectors, peer routes, and NAT. Where only larger packets fail, examine PMTUD and MSS.', [
      ['The issue repeats with large packets', 'Document tunnel overhead and ICMP delivery in both directions. Verify the MTU and MSS calculation.'],
      ['No size-dependent symptom', 'Collect matching flow records at both ends for route and selector checks.']]]
  }],
  logs: ['Logs are missing or delayed', 'Check the gateway connection before tracing delivery on the log server.', {
    gateway: ['Check the gateway log connection', 'On the gateway, verify the expected destination, connection status, and incident time.', [
      ['Connection is down or destination differs', 'Check the route, reachability, SIC status, and when the gateway last reconnected.'], ['Gateway connection is up']]],
    server: ['Verify delivery on the receiver', 'Match the time interval and sender on the log server. Compare queue, storage, and indexing status.', [
      ['The server received the record', 'Check display filters, time zone, and indexing delays.'],
      ['The record did not reach the server', 'Document the same event and time at both ends to isolate the transport failure.']]]
  }],
  services: ['A process restarts or the appliance is unstable', 'Start with WatchDog and resource pressure.', {
    watchdog: ['Read WatchDog process status', 'Look for stopped processes or unexpected restarts. Note the process role and incident time.', [
      ['A process repeatedly restarts', 'Collect its existing error logs and resource data for the same time before considering debug.'], ['Process state looks normal']]],
    disk: ['Check filesystem space', 'Compare usage and growth, particularly on log and working partitions.', [
      ['A disk is full or filling quickly', 'Identify the growing volume and check retention and existing backups. Verify ownership before removing files.'],
      ['No disk pressure', 'Correlate memory, sensor readings, and restart history with the incident.']]]
  }],
  capture: ['Find where a packet is lost', 'Choose one flow and comparable observation points.', {
    scope: ['Identify the flow and direction', 'Record source, destination, port, protocol, and test time. Separate pre-NAT from post-NAT addresses and choose ingress and egress points.', [
      ['Flow and observation points are known'], ['The flow is not yet identified', 'Choose a repeatable end-to-end connection and record direction and port before narrowing the capture scope.']]],
    compare: ['Compare captured packets', 'In Files and PCAP, compare direction, timestamps, TCP flags, or error packets.', [
      ['Packets disappear after one point', 'Record the last interface and time. Check its route, policy, or drop counters.'],
      ['Packets leave but no reply returns', 'Investigate the return path, peer, and upstream filters with evidence from both directions.']]]
  }],
  blades: ['A blade is failing or affecting performance', 'Verify enabled features and narrow the symptom with correlated counters.', {
    enabled: ['Check enabled blades', 'Confirm the relevant blade is enabled on the matching gateway and policy.', [
      ['The expected blade is not enabled', 'Verify the gateway role, installed policy, and blade status in management.'], ['IPS load or protection behavior is suspect']]],
    ips: ['Review IPS counters', 'Correlate counter changes with traffic volume, protection events, and the incident time.', [
      ['Counter changes line up with the incident', 'Identify the protection and affected traffic. Evaluate any scope change against observed evidence and risk.'],
      ['No clear IPS evidence', 'Compare blade workload and CPU over the same interval.']]]
  }],
  backup: ['A backup failed', 'Check job status and the available backup records.', {
    status: ['Read the last backup status', 'Compare the latest status, incident time, and expected destination.', [
      ['There is a successful entry'], ['Job failed or did not run', 'Check free disk space, destination access, and the last job error.']]],
    list: ['List backups on the device', 'Verify the expected file and date. Use destination-side evidence for remote backups.', [
      ['File and date match', 'Record the version, build, and storage location required for recovery.'],
      ['Expected file is missing', 'Verify the destination and access. Compare job status with the actual storage path.']]]
  }],
  'link-speed': ['A port negotiates below its expected speed', 'Distinguish a link negotiation issue from traffic capacity.', {
    link: ['Compare negotiated link settings at both ends', 'Compare speed, duplex, FEC, and optics on Gaia and the switch. Identify the physical member if the link is bonded.', [
      ['Speed, duplex, or FEC differs'], ['Both ends match', 'Measure single-flow and aggregate capacity separately. Check the bond distribution and endpoints.']]],
    errors: ['Measure physical error growth', 'Compare CRC/FCS and carrier counters over the same interval. Note recent cabling, optic, or port changes.', [
      ['Physical errors are increasing', 'Document the affected link and peer port. Change one component at a time and measure again.'],
      ['Physical counters are stable', 'Check the port profile, module compatibility, and negotiation settings at both ends.']]]
  }],
  'link-flap': ['Interface goes down and comes back intermittently', 'Find out whether the incident starts on the physical link or the logical interface.', {
    events: ['Correlate link transitions with the incident', 'Look for carrier changes in Gaia and switch logs. Record the physical port, VLAN, and bond membership.', [
      ['Physical link transitions are present'], ['Physical link is stable', 'Correlate cluster, STP, and bond member state for the same interval.']]],
    correlate: ['Identify the first affected end', 'Align clocks and compare optics and errors in both directions just before the link event.', [
      ['One port fails first', 'Prioritize its cable, optics, and physical counters.'], ['Multiple ports drop together', 'Check shared switching, power, or maintenance events against appliance uptime.']]]
  }],
  'pause-frames': ['The link is up but Ethernet pause frames increase', 'Distinguish receiver pressure, adjacent queues, and physical errors.', {
    pause: ['Compare pause direction and queue growth', 'Compare RX/TX pause, CRC, and drops at both ends over the same load window.', [
      ['Pause frames increase with latency'], ['Pause frames do not increase', 'Compare the NIC ring, switch egress queue, and endpoint load.']]],
    direction: ['Locate the receiver generating pressure', 'Correlate its ports and queues with packet rates in both directions.', [
      ['One receiver is the bottleneck', 'Record its queue and processing load before any change. Repeat the measurement.'],
      ['Pause spreads or the direction is unclear', 'Track queue growth and pause direction across adjacent hops to find the first affected point.']]]
  }],
  'bond-imbalance': ['Bond throughput is below expectations', 'Distinguish a missing member from uneven traffic distribution.', {
    members: ['Verify bond members and the peer LAG', 'Compare active members, negotiation state, and aggregate capacity at both ends. Separate single-flow and multi-flow results.', [
      ['A member is inactive', 'Check its physical link, LAG membership, and event logs at both ends.'], ['All members are active']]],
    hash: ['Measure traffic across members', 'Measure byte and packet deltas per member. Compare a single large flow with multiple flows.', [
      ['One member carries most of the load', 'Report the flow count and distinguish per-flow throughput from total bond capacity.'],
      ['Distribution is balanced', 'Compare endpoints, VPN, and firewall processing under the same load.']]]
  }],
  'stp-events': ['Brief outages after a switch change', 'Distinguish STP convergence from physical link or routing issues.', {
    topology: ['Check STP topology at the outage time', 'Find the root bridge, port role changes, and reconvergence timestamps for the VLAN.', [
      ['Root or port role changes'], ['No concurrent STP event', 'Check link, bond, and routing changes at the same time.']]],
    port: ['Identify the port that started the change', 'Compare BPDUs and topology notices on both neighbors. Verify uplink, access port, and native VLAN roles.', [
      ['A single port initiated the change', 'Share the port sequence, expected STP role, and timestamps with the network team.'],
      ['Multiple VLANs were affected', 'Check the shared root, switch restart, and uplink events together.']]]
  }],
  'route-oscillation': ['Default route or next hop keeps changing', 'Find when the path changed and compare it with the return path.', {
    route: ['Compare route selection over two time windows', 'Record the most specific route, default routes, metrics, and outgoing interface in healthy and failing conditions.', [
      ['Next hop changes during the incident'], ['Route stays stable', 'Check the peer return route, then investigate link or application behavior.']]],
    neighbor: ['Correlate route changes with neighbor events', 'Compare adjacency, monitoring, and port events. Distinguish expected equal-cost routing from a change.', [
      ['Neighbor or link changed at the same time', 'Map routing and port events to the changing next hop.'],
      ['Adjacency stays stable', 'Check static route preference and any context-specific routing decisions.']]]
  }],
  'asymmetric-path': ['Traffic is one-way or ICMP Redirect appears', 'Trace the same connection in both directions to verify the path.', {
    route: ['Map forward and return routes', 'Record next hops in both directions at the same time. Include translated addresses if NAT applies.', [
      ['Return traffic uses a different interface or device'], ['Both directions follow the same path', 'Compare captures and the firewall or NAT rule for returning traffic.']]],
    evidence: ['Find the last return packet observation', 'Use a focused PCAP to match the return packet and any ICMP Redirect to the affected flow.', [
      ['Return path bypasses the expected stateful device', 'Document routing, NAT, and firewall evidence for the same flow and verify the expected path.'],
      ['The asymmetry is expected', 'Verify how state is handled on both paths and measure where the packet disappears.']]]
  }],
  'arp-capacity': ['New IP neighbors fail while existing ones still work', 'Distinguish ARP table capacity from Layer 2 or VLAN access.', {
    neighbors: ['Check neighbor table occupancy and errors', 'Look for unresolved neighbors, growth, and overflow logs in the affected device context.', [
      ['Overflow or rising occupancy is visible'], ['Only one VLAN or a few IPs are affected', 'Compare ARP requests and answers, VLAN, and ownership at both ends.']]],
    scope: ['Determine where growth comes from', 'Find which interfaces and segments add new neighbors. Distinguish a burst from normal growth.', [
      ['One segment accounts for most growth', 'Verify its neighbor behavior and assess capacity for the device and release.'],
      ['Growth is spread across the network', 'Document current occupancy, growth rate, and platform capacity.']]]
  }],
  'vlan-mismatch': ['One VLAN fails or has tagging errors', 'Distinguish tagged, native, and unexpected frames at the right point.', {
    ports: ['Compare the physical port and VLAN definition', 'Record the VLAN ID, port, and peer trunk permissions. Check each physical member if bonded.', [
      ['The VLAN is missing or a tagging mismatch is suspected'], ['Port and VLAN agree', 'Check ARP, routing, MTU, and policy for that VLAN.']]],
    tag: ['Verify how the frame is tagged on arrival', 'Take a focused sample on the physical ingress. Consider the effect of VLAN offload on what the capture shows.', [
      ['Tag is missing or different', 'Compare access, trunk, and native VLAN configuration on the affected member and peer.'],
      ['Tag is correct at ingress', 'Check the logical interface, routing, and policy, then verify the next capture point.']]]
  }],
  'intermittent-peak': ['Intermittent issues with clean spot checks', 'Align CPU, NIC, and traffic samples around the incident.', {
    timeline: ['Build the event timeline', 'Record start, end, direction, and affected services. Review CPView or saved samples for the same window.', [
      ['A short spike is present'], ['No samples cover the incident', 'Collect CPU, packet rate, port, and latency samples at shorter intervals during the next event.']]],
    align: ['Find the metric that rises first', 'Compare CPU type, port loss, new connection rate, and change events on one timeline.', [
      ['Port or queue counters rise first', 'Investigate the link and queues. Keep comparable busy and healthy samples.'],
      ['CPU or a policy event stands out', 'Narrow the event by core role, processing path, and policy timing.']]]
  }],
  'single-flow': ['One flow is slow but aggregate throughput is fine', 'Measure per-flow limits and appliance capacity separately.', {
    shape: ['Compare single-flow and multi-flow results', 'Use the same endpoints and direction. Record RTT, packet size, retransmissions, and endpoint CPU or disk limits.', [
      ['Only a single flow hits a limit'], ['Aggregate throughput is also low', 'Compare packet rate, processing path, and NIC loss for the same traffic.']]],
    core: ['Observe CPU and queue distribution for the flow', 'Compare worker, core, and physical member utilization using the same endpoints.', [
      ['One core or member is saturated', 'Separate per-flow and aggregate results. Verify supported load distribution for the platform and release.'],
      ['No core or member is saturated', 'Check TCP windows, RTT, retransmissions, and the application endpoint.']]]
  }],
  'pps-bottleneck': ['Packet-rate limit at low Mbps', 'Measure bit rate, packet rate, and new connection work separately.', {
    traffic: ['Measure packet size and rate', 'Record PPS, Mbps, average packet size, and new session rate for the incident and a normal period.', [
      ['Small packets or a PPS spike stand out'], ['Packet rate is normal', 'Check time series for new connections, blade workload, and disk activity.']]],
    cpu: ['Identify CPU work during the PPS spike', 'Align packet-handling cores, SoftIRQ, and worker load over the same window.', [
      ['SoftIRQ or SND pressure is visible', 'Compare NIC drop changes and queue distribution.'], ['Workers or user space dominate', 'Compare processing path, blades, and new connection rate.']]]
  }],
  'rx-queue': ['RX drops continue with Multi-Queue enabled', 'Verify that traffic is actually distributed across enabled queues.', {
    queues: ['Check Multi-Queue on the affected port', 'Record the port, NIC driver, active queue count, and distribution. Verify the reported scope for this platform.', [
      ['Queues are enabled'], ['Expected queues are inactive', 'Verify release and model support, SND resources, and interface eligibility in vendor guidance.']]],
    drops: ['Compare RX deltas and queue load', 'Take two samples under comparable load and compare drops, overruns, and per-core or per-port utilization.', [
      ['Drops are concentrated on one port or queue', 'Compare per-queue traffic, interrupts, and driver counters for the same period.'],
      ['Other ports are affected too', 'Compare packet rate, adjacent devices, and concurrent events.']]]
  }],
  'queue-delay': ['Latency rises under load with little loss', 'Distinguish queueing and bufferbloat from baseline RTT.', {
    delay: ['Compare idle and loaded latency', 'Using the same endpoints, record unloaded and loaded RTT, variation, throughput, and direction.', [
      ['Latency consistently rises with load'], ['Latency does not follow load', 'Measure application, DNS, and routing effects separately.']]],
    queue: ['Locate the first growing queue', 'Compare NIC ring, switch egress, and WAN bottleneck counters over the same interval.', [
      ['One queue accounts for the increase', 'Report delay and loss together. Evaluate queue changes under comparable load with a rollback plan.'],
      ['NIC and switch queues are stable', 'Inspect WAN or endpoint queues, CPU, and disk.']]]
  }],
  'softirq-hot-core': ['One CPU core has high SoftIRQ load', 'Distinguish interrupt work from firewall worker load.', {
    cpu: ['Identify what the busy core is doing', 'Compare user, system, and SoftIRQ time per core during the incident.', [
      ['SoftIRQ or SND dominates'], ['A worker or process dominates', 'Use the CoreXL worker or blade and daemon workflow.']]],
    interrupts: ['Map the load to NICs and queues', 'Collect IRQ and SoftIRQ deltas by port and queue, along with RX changes.', [
      ['One NIC or queue dominates', 'Verify Multi-Queue, driver support, and active affinity against platform guidance.'],
      ['Load is spread across ports', 'Compare aggregate PPS and physical core capacity with a healthy sample.']]]
  }],
  'worker-skew': ['CoreXL workers are unevenly loaded', 'Distinguish large flows, dynamic balancing, and affinity effects.', {
    workers: ['Compare worker load and connections', 'Measure connection counts and CPU by worker. Identify any exceptionally large flows.', [
      ['The same worker stays hot'], ['Load moves between workers', 'Extend sampling to distinguish peaks from a persistent imbalance.']]],
    placement: ['Check balancing and CPU placement', 'Compare supported balancing state, physical CPU siblings, and manual worker or daemon affinity.', [
      ['Roles overlap on a physical core', 'Record the overlapping roles and topology. Plan a comparable measurement before persistent changes.'],
      ['The imbalance follows specific flows', 'Measure per-flow capacity and verify supported large-flow handling for the release.']]]
  }],
  'smt-capacity': ['More logical cores did not improve capacity', 'Separate physical cores, logical siblings, and actual work distribution.', {
    inventory: ['Record the model and CPU topology', 'Verify physical and logical cores, SND and worker counts, and license context. Compare with the previous baseline.', [
      ['Work overlaps on the same physical core'], ['CPU placement is similar', 'Check whether packet rate, new sessions, and NIC capacity were measured under the same load.']]],
    workload: ['Separate VPN, NIC, and firewall work', 'Compare high CPU roles and ensure packet size and stream counts match the previous measurements.', [
      ['VPN or SND pressure increased', 'Report crypto and packet processing separately. Verify supported placement for the model.'],
      ['Process or memory pressure is present', 'Correlate swap and memory changes. Compare them alongside, and independently of, the topology change.']]]
  }],
  'nic-driver-regression': ['Port errors started after an upgrade or NIC change', 'Compare new driver and NIC behavior with a healthy baseline.', {
    compare: ['Compare the interface and device inventory', 'Compare release, NIC model, driver, and port state with the last healthy sample. Identify where errors first appear.', [
      ['The failure follows a port or driver change'], ['Multiple devices are affected at once', 'Check shared switching, trunks, and traffic changes at the same time.']]],
    driver: ['Identify counter types and check NIC compatibility', 'Compare driver errors, CRC, no-buffer, and pause deltas at both ends under the same traffic.', [
      ['Evidence points to a physical link or peer port', 'Record both endpoints and the first error time.'],
      ['The new driver or NIC is the common factor', 'Include model, release, driver, counter deltas, and compatibility details in the support case.']]]
  }],
  'policy-slowdown': ['Latency increased after a policy installation', 'Compare policy timing, active blades, and user traffic.', {
    install: ['Verify the installed policy and time', 'Compare the incident with the installation time on the correct gateway and package.', [
      ['The slowdown coincides with installation'], ['Time or device does not match', 'Align timestamps and check traffic and other events before attributing the slowdown to policy.']]],
    difference: ['Find the change that affects the flow', 'Compare the rule, log volume, domain objects, and blade coverage before and after installation.', [
      ['A specific rule or inspection stands out', 'Record the flow, rule, and measurement for the change owner. Verify with comparable load.'],
      ['No specific change stands out', 'Compare packet processing paths and CPU roles under comparable traffic.']]]
  }],
  'firewall-path': ['SecureXL usage drops or Firewall Path increases', 'Compare traffic load, processing path, and affected flows.', {
    paths: ['Compare processing paths and reason counters', 'Sample the same device and context during healthy and affected periods. Compare path shares alongside total packet volume.', [
      ['Path shares or reason counters changed'], ['Share is normal but traffic increased', 'Measure packet and session rates. A rising cumulative counter alone does not demonstrate an acceleration failure.']]],
    flow: ['Narrow the change to a traffic class', 'Match the increase to an application, protocol, packet size, or inspection scope.', [
      ['The change repeats for a specific traffic class', 'Compare a healthy example and verify its expected processing path on this release.'],
      ['The traffic class is unclear', 'Collect PPS, size, and blade breakdowns. Save raw counters and sampling intervals.']]]
  }],
  'fragment-overhead': ['Large packets fragment or are retransmitted', 'Distinguish IP fragmentation, TCP retransmission, and path MTU.', {
    packets: ['Compare IP headers at ingress and egress', 'Check packet size, IP fragment fields, and related ICMP errors for the same flow.', [
      ['Fragmentation or an MTU error is visible'], ['Only TCP retransmission is visible', 'Trace the first loss and compare queueing for the same connection.']]],
    location: ['Locate the first fragmentation or loss', 'Record observation points, tunnel or tag overhead, and matching path counters in both directions.', [
      ['One segment introduces the difference', 'Verify its effective MTU and the return path for ICMP errors.'],
      ['Only one capture point looks different', 'Cross-check NIC offload and capture placement against the peer.']]]
  }],
  'session-capacity': ['New connections fail while existing sessions stay up', 'Compare connection counts, establishment rates, and memory pressure.', {
    table: ['Read active and peak connection counts', 'Compare the incident with normal load in the same device context. Identify which new connections fail.', [
      ['Table or new-session rate is under pressure'], ['Connection counts look normal', 'Check the NAT mapping, application response, and accept or drop log for the same flow.']]],
    memory: ['Correlate memory pressure with session growth', 'Collect memory and swap during the same traffic window. Compare the busiest segment with baseline.', [
      ['Memory and connection counts are both under pressure', 'Identify session sources, lifetimes, and growth before evaluating capacity.'],
      ['Memory is normal but session rate is high', 'Compare connection setup time and Accept Template usage under comparable load.']]]
  }],
  'rate-limit-events': ['Rate-limit events or legitimate connection loss at peak load', 'Distinguish protection events from a general capacity issue.', {
    events: ['Correlate protection events with affected services', 'Record the timing of authorized flow outcomes, session rate, and protection events.', [
      ['Failures coincide with rate-limit events'], ['No protection event correlates', 'Compare connection counts, CPU, and NIC losses over the same window.']]],
    settings: ['Verify the active protection and intended scope', 'Where supported, read protection status and confirm the expected service and policy scope with the security team.', [
      ['Protection and service scope match', 'Share incident volume, an example of affected legitimate traffic, and the service impact.'],
      ['Scope is unclear or cannot be read', 'Verify the release and policy protection status using vendor documentation.']]]
  }],
  'accept-rate': ['New session setup rate has dropped', 'Measure connection establishment independently of throughput.', {
    templates: ['Compare templates with connection rate', 'Record connection setup time and supported template counters at healthy and affected load. Note traffic mix changes.', [
      ['Template behavior changed for the same flow type'], ['No clear template difference', 'Compare endpoint SYN response timing, connection counts, and capacity for the same period.']]],
    rules: ['Verify the affected flow’s rule and policy scope', 'Compare installation time, logging scope, and matching rules with a healthy sample.', [
      ['A policy change affects specific flows', 'Document the rule and sample. Verify template support for the release in vendor guidance.'],
      ['The policy is the same', 'Compare packet size, TLS or application scope, and session setup rate.']]]
  }],
  'nat-peak': ['NAT connections fail at peak load', 'Distinguish translation scope and capacity from general session pressure.', {
    scope: ['Find the matching NAT rule and translated address', 'Compare a working and a failing connection by rule, address, service, and event time.', [
      ['One NAT rule or translated address stands out'], ['Flows without NAT are also affected', 'Compare connection counts, CPU, and network loss over the same interval.']]],
    capacity: ['Compare connection pressure and NAT behavior', 'Correlate the connection table, NAT errors, and use of translated addresses.', [
      ['Load is concentrated in one translation group', 'Document the affected rule, scope, capacity, and topology.'],
      ['No translation concentration is apparent', 'Verify pre- and post-NAT routes and the NAT installation target.']]]
  }],
  'idle-tcp-reset': ['A TCP session drops after an idle period', 'Distinguish idle timeout, active resets, and intermediary state.', {
    observe: ['Match idle duration with the disconnect', 'Measure time from the last data to the first failure for the same service. Check for RST, FIN, silent loss, or retransmissions.', [
      ['It repeats after a similar idle period'], ['Idle durations vary', 'Correlate failover, endpoint, and route events with each disconnect.']]],
    origin: ['Identify where the connection closes', 'Compare bidirectional captures and logs. Record idle timeouts on the gateway, endpoints, and any proxy.', [
      ['It matches an intermediary timeout', 'Document the service timeout and expected application keepalive. Assess the impact before changes.'],
      ['An endpoint closes the connection', 'Correlate application logs with packet timestamps and check the endpoint session lifetime.']]]
  }],
  'vpn-pmtu': ['Small VPN packets work but large transfers stall', 'Isolate IPsec overhead and path MTU in both directions.', {
    size: ['Verify whether loss depends on packet size', 'Compare small and large authorized test flows in the same direction. Record retransmissions, IP fragments, and ICMP MTU errors.', [
      ['A size threshold is visible'], ['Loss does not depend on packet size', 'Check tunnel state, selectors, routing, and IKE events.']]],
    path: ['Compare path MTU inside and outside the tunnel', 'Verify overhead, the smallest path MTU, SYN MSS values, and delivery of ICMP errors in both directions.', [
      ['ICMP errors or large packets disappear at one point', 'Document the affected segment and size limit in each direction. Verify with the endpoint and WAN teams.'],
      ['MTU evidence is consistent', 'Compare SND and worker load, endpoints, and queues at the same packet size.']]]
  }],
  'vpn-crypto-cpu': ['A single core saturates under VPN load', 'Isolate crypto workload from firewall processing capacity.', {
    cpu: ['Sample CPU during VPN load', 'Compare per-peer and per-tunnel rates with per-core CPU. Record crypto, SND, and worker roles.', [
      ['A CPU role saturates with VPN load'], ['CPU is not saturated', 'Compare packet size, flow count, and RTT on the same tunnel.']]],
    profile: ['Check supported acceleration and distribution', 'Match the model, release, and active tunnel type with supported crypto acceleration.', [
      ['One tunnel or flow dominates', 'Report per-flow and total VPN capacity separately. Repeat under equivalent load.'],
      ['Load is spread across tunnels', 'Document crypto, traffic shape, and CPU distribution in the capacity analysis.']]]
  }],
  'vpn-flaps': ['A VPN tunnel repeatedly drops and reestablishes', 'Separate rekeying, peer reachability, and local path changes.', {
    ike: ['Align IKE events at both ends', 'Record retransmissions, tunnel-down time, and the first reestablishment for the same peer.', [
      ['The failure repeats at a consistent interval'], ['Failures are irregular or affect multiple peers', 'Check shared uplinks, routing, and appliance load together.']]],
    peer: ['Separate rekeying from reachability changes', 'Compare peer lifetimes, liveness logs, and route changes for the same event.', [
      ['The drop coincides with rekeying', 'Verify lifetimes and proposals at both ends and observe the next cycle.'],
      ['Peer reachability is interrupted', 'Check the external path and network events before the tunnel reconnects.']]]
  }],
  'cluster-sync-loss': ['Existing sessions drop after failover', 'Distinguish a role change, sync loss, and the affected service scope.', {
    links: ['Verify sync interfaces on both members', 'Record sync ports, VLANs, and link state at both ends and compare with failover events.', [
      ['Sync path and roles are known'], ['Sync link is inconsistent', 'Collect VLAN, physical error, and queue evidence at both ends. Check member state.']]],
    history: ['Compare synchronization and affected services', 'Record pre-failover sync counters, PNOTEs, and failed flows. Check synchronization scope for the affected services.', [
      ['A sync error coincides with failover', 'Save counter changes and times from both members. Verify the sync path and installed builds.'],
      ['Only specific services fail without obvious sync errors', 'Check their state sharing and reconnection behavior using a corresponding test record.']]]
  }],
  'cluster-load-skew': ['Load is uneven across cluster members', 'Compare cluster mode, traffic distribution, and synchronization load.', {
    mode: ['Read member roles and mode', 'Compare reported roles, mode, and traffic handling with the intended design.', [
      ['Load sharing is expected'], ['The design is active/standby', 'Compare the active member’s CPU, packet rate, and interface load with a healthy window.']]],
    distribution: ['Measure traffic and sync load per member', 'Compare PPS, active sessions, large flows, and sync traffic at the same time.', [
      ['Traffic is concentrated on one member or direction', 'Identify its ingress points and flows. Compare member roles and paths.'],
      ['Sync load stands out', 'Document sync link utilization, loss, and session setup rates for both members.']]]
  }],
  'cluster-ccp-flap': ['ClusterXL members change roles frequently', 'Establish the order of CCP loss, PNOTEs, physical link events, and load.', {
    pnote: ['Build a timeline of PNOTEs and role changes', 'Record the first PNOTE, port event, and role change on both members. Align their clocks.', [
      ['Cluster communication or a port signal stands out'], ['A different subsystem raises the PNOTE', 'Start with that subsystem’s resources, processes, and logs.']]],
    ccp: ['Compare CCP and port evidence on both members', 'Determine which direction lost communication and whether a link changed at the same time.', [
      ['One member or interface fails first', 'Include the interface, VLAN, and CCP and PNOTE times in the support record.'],
      ['No physical symptoms appear', 'Compare CPU, packet rate, release, and Jumbo Hotfix across both members.']]]
  }],
  'traffic-class-delay': ['Only one traffic class slows during peak hours', 'Match the application, QoS class, and actual egress queue.', {
    class: ['Identify the traffic class and direction', 'Compare markings, service rules, and egress ports for healthy and affected authorized flows in the same direction.', [
      ['Only one class or service is affected'], ['All classes are affected', 'Check overall interface load, queue depth, and CPU.']]],
    output: ['Compare class measurements with physical queue growth', 'Align latency, loss, class and drop counters, and total egress utilization during healthy and peak periods.', [
      ['Class counters match the symptom', 'Verify rule scope and expected class behavior with the network team.'],
      ['Egress loss or delay is not class-dependent', 'Sample the same direction at the upstream device and application endpoints.']]]
  }],
  'ips-load': ['CPU rises with IPS or Threat Prevention enabled', 'Correlate protections, traffic mix, and workload in the same window.', {
    counters: ['Check counters and protection events', 'Compare gateway IPS counters, protection names, CPU, and traffic volume over the same period.', [
      ['A protection or traffic group stands out'], ['Counters do not match the incident', 'Check HTTPS, application classification, and packet processing metrics separately.']]],
    measure: ['Define the affected traffic class', 'Match protection events to symptom, source, destination service, and time. Keep a normal sample.', [
      ['It repeats on the same traffic type', 'Verify the expected protection impact and processing path with current vendor guidance before changing scope.'],
      ['Load rises across the whole traffic mix', 'Report packet processing cost separately from traffic growth.']]]
  }],
  'url-latency': ['URL classification is delayed or missing', 'Separate category retrieval, update freshness, and web application latency.', {
    status: ['Verify blade status and update timing', 'Compare URL Filtering, data update time, and policy on the gateway and management server.', [
      ['Blade is active, but category is delayed or missing'], ['Blade status or updates differ', 'Check installed policy, gateway update errors, and DNS at the event time.']]],
    timing: ['Measure phases of comparable requests', 'Compare DNS, TCP and TLS setup, and first response time for the same user and gateway path. Record category and event details.', [
      ['The category phase is delayed', 'Record lookup time, matching policy, and gateway connectivity.'],
      ['DNS, TLS, or the remote endpoint is responsible', 'Investigate the first delayed stage using the corresponding application, network, or inspection workflow.']]]
  }],
  'https-inspection-latency': ['HTTP is normal but HTTPS is slow', 'Distinguish TLS setup, HTTPS Inspection, and remote application delays.', {
    timing: ['Measure TLS setup and first response separately', 'For the same user, destination, and time, compare TCP connect, TLS handshake, and first application response.', [
      ['TLS or inspection takes longer'], ['TLS finishes normally but the response is slow', 'Investigate the remote endpoint and return path, then correlate with gateway measurements.']]],
    inspection: ['Verify inspection scope and current load', 'Compare the matching HTTPS Inspection rule, TLS errors, CPU, and processing path for the affected traffic.', [
      ['Inspection load matches the incident', 'Record rules, applications, and utilization. Verify expected cost and the certificate chain.'],
      ['Inspection and CPU look normal', 'Compare TLS events at both endpoints and check for retransmissions.']]]
  }],
  'log-volume': ['Log delivery slows when volume increases', 'Locate the delay at the gateway, log server, or SIEM.', {
    stages: ['Track the event across delivery stages', 'Compare gateway event time, Check Point server time, and SIEM receipt. Record time zone and clock offsets.', [
      ['Logs are late before reaching the Check Point server'], ['Only SIEM delivery is delayed', 'Compare Log Exporter, the SIEM input queue, and the same event timestamp.']]],
    storage: ['Compare storage and log load on the server', 'On the log server, correlate free space, incoming volume, indexing, and queue delays.', [
      ['Disk or indexing load matches the incident', 'Compare the busiest rules and sources with retention and indexing plans.'],
      ['Server and disk look normal', 'Verify gateway log connectivity, routing, and transfer events for the same times.']]]
  }],
  'swap-growth': ['Available memory falls or swap keeps growing', 'Distinguish growing cache from real memory pressure.', {
    memory: ['Compare memory across two windows', 'Compare available memory, reclaimable cache, and swap before and during the incident.', [
      ['Available memory falls or swap is active'], ['Cache grows without pressure', 'Repeat under the same load and check NIC, CPU, or disk latency.']]],
    owner: ['Correlate memory growth with processes and sessions', 'Align process memory, active sessions, incident time, and disk I/O.', [
      ['One process keeps growing', 'Record the process, release, and growth rate. Share the time series with the owner or support.'],
      ['Memory grows with session count', 'Evaluate traffic shape, session lifetime, and platform capacity together.']]]
  }],
  'disk-growth': ['Disk fills quickly or writes are slow', 'Identify the filesystem and the data driving growth.', {
    volume: ['Identify the affected filesystem', 'Compare space and utilization by filesystem. Separate logs, backups, indexes, and working data.', [
      ['One filesystem is filling quickly'], ['There is sufficient space', 'Check I/O wait and storage health over the same interval.']]],
    growth: ['Find the growing data and owning process', 'Correlate growth with retention jobs, rotation, backups, or indexing.', [
      ['Growth follows a known job', 'Verify retention, transfer, and rotation with the data owner.'],
      ['Growth comes from an unexpected source', 'Record process, file owner, and growth rate. Preserve evidence before cleanup.']]]
  }],
  'thermal-throttle': ['Appliance runs hot or CPU frequency drops', 'Correlate hardware sensors with the performance incident and load.', {
    sensors: ['Review sensors and hardware history', 'Compare temperature, fans, voltage, and CPU frequency between healthy and busy periods.', [
      ['A sensor or frequency event follows load'], ['Hardware indicators are normal', 'Check CPU roles, traffic, power, and maintenance events separately.']]],
    hardware: ['Verify chassis and environmental conditions', 'Check model-specific sensor ranges, airflow, and alarms. Compare against a healthy peer where available.', [
      ['The chassis or environment differs', 'Include sensor times, model inventory, and performance changes in the support case.'],
      ['Only CPU frequency changes', 'Verify expected power management and load; compare multiple frequency samples.']]]
  }],
  'post-change-regression': ['Performance is still poor after a change', 'Retest with comparable load and find the current bottleneck.', {
    baseline: ['Match pre-change and post-change conditions', 'Use the same endpoints, direction, packet size, flow count, and measurement duration. Record the change time and variable.', [
      ['The measurements are comparable'], ['The measurement profiles differ', 'Reproduce the baseline profile or store the result as a new baseline.']]],
    result: ['Compare latency, loss, and session rates together', 'Check for trade-offs between metrics and whether the bottleneck moved to another hop.', [
      ['The improvement is repeatable', 'Record the baseline, the new result, and the new capacity boundary.'],
      ['The issue persists or a new limit appears', 'Record which metric worsened, the first affected hop, and the condition for reverting the change.']]]
  }]
};

const englishCaseText = {
  'module-ports': ['Sadece bazı Check Point bileşenleri birbirine erişemiyor', 'Only some Check Point components can communicate',
    'An operation between management, logging, or the gateway times out.',
    'Identify which component initiates the failing operation. Compare source, destination, and direction with the relevant row, then verify the flow in firewall logs.',
    'The community reference maps R8x component roles to traffic directions and services. Verify the ports for your role and release.'],
  'rx-drops': ['RX drop sayısı artıyor ve gecikme hissediliyor', 'RX drops rise alongside latency',
    'A receive drop counter increases on one interface while users report delays.',
    'Take two samples at both ends. If one link accounts for the increase, check CRC, speed, and port state before testing physical components one at a time.',
    'The author reported that replacing the cable resolved the latency.'],
  'busy-slow-path': ['CPU pikinde slow path de artıyor', 'Slow path increases during a CPU spike',
    'CPU, slow-path counters, and drops all seem to rise together.',
    'Compare total packet rate, slow-path share, and drops during and before the spike. Determine whether load or processing distribution changed.',
    'The accepted analysis found that ingress traffic and drops rose together while most traffic still used the accelerated path.'],
  'ccp-flaps': ['Küme üyesi kısa sürelerle durum değiştiriyor', 'A cluster member repeatedly changes state',
    'ClusterXL changes roles and shows CCP or PNOTE warnings.',
    'Compare PNOTE times, CCP losses, CPU load, and hotfix levels on both members. Verify release-specific findings against vendor notes.',
    'Accepted replies correlated CCP loss, PNOTE changes, and load to narrow the issue.'],
  'vpn-invalid-id': ['IPsec günlüğünde invalid ID görünüyor', 'The IPsec log reports an invalid ID',
    'VPN negotiation starts but fails while establishing a traffic selector.',
    'Collect local and remote selectors for the failure on both peers. Compare networks, masks, and directions.',
    'The author confirmed an encryption-domain mismatch.'],
  'unexpected-proxy-arp': ['Ağ geçidi beklenmeyen adresler için ARP yanıtı veriyor', 'Gateway answers ARP for unexpected addresses',
    'An interface starts answering for unexpected addresses after a change.',
    'Identify the answered addresses and interface. Compare the NAT object range and type with the installed policy target.',
    'A broad network object had incorrectly been configured for automatic static NAT. The object’s NAT type was corrected.'],
  'nat-install-target': ['Manuel NAT çalışıyor, otomatik NAT devreye girmiyor', 'Manual NAT works but automatic NAT does not',
    'An equivalent manual rule works but the automatic rule does not, especially after a gateway change.',
    'Compare the automatic NAT installation target with the new gateway. Verify the generated rule and where it was installed.',
    'The author reported that updating the installation target restored automatic NAT.'],
  'missing-siem-fields': ['SIEM’de hedef IP ya da port boş görünüyor', 'Destination IP or port is missing in the SIEM',
    'Fields visible in Check Point are absent from some records received by QRadar.',
    'Compare the raw initial event with subsequent updates for the same connection. Determine whether data is lost during export or parsing.',
    'In this case, semi-unified Log Exporter output restored the missing fields.'],
  'exporter-mapping': ['Yükseltme sonrası Log Exporter eşleme hatasıyla duruyor', 'A Log Exporter mapping error follows an upgrade',
    'The exporter fails to start and reports an XML mapping error.',
    'Record the first error, hotfix take, format, and most recent successful export. Check the matching fix and service status for your release.',
    'The author restored export on R82.10 after applying the relevant take and recreating the exporter.'],
  'url-gateway-updates': ['URL kategorileri kural uygulanmasına rağmen çalışmıyor', 'URL categories do not work despite a matching rule',
    'Management reports current updates but the gateway does not classify as expected.',
    'Compare update versions and timestamps on management and the gateway. Check DNS and update status on the gateway.',
    'The accepted reply found missing gateway updates and reported recovery after DNS and database fixes.'],
  'exporter-repeat-events': ['Aynı bağlantı SIEM’de birkaç kez görünüyor', 'One connection appears several times in the SIEM',
    'Several events share the same connection ID but occur at different times.',
    'Group events by connection ID and order by time. Compare the fields added in each update and record the exporter mode.',
    'Semi-unified export includes fields known at each emission. Later updates can still appear as separate events.'],
  'os-backup-scope': ['Yedek aracı yalnızca Gaia ayarlarını alıyor', 'The backup tool only captures Gaia settings',
    'Automated backups contain interface and routing settings but no management objects or policy.',
    'Verify the role of the backed-up device and the data collected by the tool. Find the correct database export for management recovery.',
    'Gaia operating system configuration and the Security Management database are separate backup scopes.']
};

function englishCase(item) {
  const words = englishCaseText[item.id];
  return words?.[0] === item.title ? words.slice(1) : null;
}
