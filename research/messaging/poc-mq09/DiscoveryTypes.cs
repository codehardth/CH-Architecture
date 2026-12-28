// DISC01 already compiles the MQ06 observation types, topic matcher and policy.
// Its JSON Wire and the AMQP Wire in MQ06 are different, unrelated types.
extern alias DiscoveryLab;
global using Binding = DiscoveryLab::Binding;
global using Contract = DiscoveryLab::Contract;
global using Subscription = DiscoveryLab::Subscription;
global using Publisher = DiscoveryLab::Publisher;
global using Receipt = DiscoveryLab::Receipt;
global using Snapshot = DiscoveryLab::Snapshot;
global using Topic = DiscoveryLab::Topic;
global using Policy = DiscoveryLab::Policy;
global using Graph = DiscoveryLab::Graph;
global using Messaging = DiscoveryLab::Messaging;
global using JsonWire = DiscoveryLab::Wire;
