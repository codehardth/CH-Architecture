# The rules of ../poc-disc06/Core/Resolver.cs, clause by clause. Input is {input, policy, today}.
package ch.resolution

dimensions := ["service", "method", "engine", "contract", "queue", "handler"]

severity := {"Pass": 0, "Review": 1, "Block": 2, "CheckFailed": 3}

covers(broad, _) if broad == null

covers(broad, narrow) if broad == narrow

within(broad, narrow) if covers(broad, narrow)

within(broad, narrow) if {
	broad != null
	narrow != null
	startswith(narrow, concat("", [broad, "/"]))
}

includes(broad, narrow) if {
	broad.domain == narrow.domain
	every name in dimensions {
		covers(broad[name], narrow[name])
	}
	within(broad.path, narrow.path)
}

lowered(scope) := scope if scope.path == null

lowered(scope) := object.union(scope, {"path": lower(scope.path)}) if scope.path != null

unbounded(scope, target) := object.union(scope, {"method": null}) if target.method == "*"

unbounded(scope, target) := scope if target.method != "*"

concerns(scope, target) if {
	not includes(scope, target)
	includes(lowered(unbounded(scope, target)), lowered(target))
}

expand(pattern, _) := pattern if not startswith(pattern, "{resource}.")

expand(pattern, target) := concat("", [resource(target), trim_prefix(pattern, "{resource}")]) if {
	startswith(pattern, "{resource}.")
	resource(target)
}

expand(pattern, target) := null if {
	startswith(pattern, "{resource}.")
	not resource(target)
}

resource(target) := segment if {
	target.path != null
	startswith(target.path, "/api/")
	segment := split(trim_prefix(target.path, "/api/"), "/")[0]
	regex.match(`^[A-Za-z0-9_-]+$`, segment)
}

finding(level, code) := {"level": level, "code": code}

evaluate(fact, expected) := messaging(fact, expected) if fact.target.domain == "Messaging"

evaluate(fact, expected) := http(fact, expected) if fact.target.domain == "Http"

messaging(fact, expected) := finding("Review", "UnknownProcessing") if {
	fact.mode == null
} else := finding("Block", "ProcessingMismatch") if {
	fact.mode != expected
} else := finding("Block", "MissingInboxRow") if {
	expected == "durable-inbox"
	fact.inboxRow == false
} else := finding("Review", "UnverifiedInbox") if {
	expected == "durable-inbox"
	fact.inboxRow == null
} else := fact["default"] if {
	fact["default"].level == "Review"
} else := finding("Pass", "ProcessingConfirmed")

http(fact, expected) := finding("Block", fact["default"].code) if {
	fact["default"].code in {"AllowAnonymous", "NoPolicy"}
} else := fact["default"] if {
	fact["default"].code in {"UnresolvedEvidence", "UnmodelledRequirement", "AuthenticationFinding"}
} else := finding("Block", "PermissionIsOptional") if {
	not expected in fact.required
	expected in fact.alternatives
} else := finding("Block", "PermissionNotRequired") if {
	not expected in fact.required
} else := fact["default"] if {
	fact["default"].level == "Review"
} else := finding("Pass", "PermissionRequired")

matching(target) := {rule.id: rule | some rule in input.policy.conventions; includes(rule.scope, target)}

best(matches) := {id: rule |
	some id, rule in matches
	not narrower(matches, rule)
}

narrower(matches, rule) if {
	some other in matches
	other.scope != rule.scope
	includes(rule.scope, other.scope)
}

defaults := {"Http": "default-http", "Messaging": "default-messaging"}

selected(winners, target) := [defaults[target.domain]] if count(winners) == 0

selected(winners, _) := sort(object.keys(winners)) if count(winners) > 0

uncertain(target) if {
	some rule in input.policy.conventions
	concerns(rule.scope, target)
}

before(fact, winners) := finding("Review", "UnboundedMethod") if {
	uncertain(fact.target)
	fact["default"].level == "Pass"
	fact.target.method == "*"
} else := finding("Review", "PathCaseDiffers") if {
	uncertain(fact.target)
	fact["default"].level == "Pass"
} else := fact["default"] if {
	count(winners) == 0
} else := fact["default"] if {
	fact["default"].level in {"Block", "CheckFailed"}
} else := finding("Review", "UnresolvedResource") if {
	null in requirements(winners, fact.target)
} else := finding("Review", "AmbiguousConvention") if {
	count(requirements(winners, fact.target)) > 1
} else := evaluate(fact, expected(winners, fact.target))

requirements(winners, target) := {expand(rule.require, target) | some rule in winners}

expected(winners, target) := value if {
	values := requirements(winners, target)
	count(values) == 1
	some value in values
} else := null

waives(entry, fact, _, prior) if {
	entry.allow == "anonymous"
	prior.code == "AllowAnonymous"
	fact["default"].code == "AllowAnonymous"
}

waives(entry, fact, winners, prior) if {
	entry.allow == fact.mode
	expected(winners, fact.target) == "durable-inbox"
	prior.code == "ProcessingMismatch"
	fact["default"].level == "Pass"
}

approved(fact, ids, winners, prior) := entry.id if {
	some entry in input.policy.exceptions
	entry.target == fact.target
	input.today <= entry.expires
	not uncertain(fact.target)
	ids == [entry.rule]
	waives(entry, fact, winners, prior)
} else := null

outcome(null, prior) := prior

outcome(id, _) := finding("Pass", "ApprovedException") if id != null

decide(fact) := {
	"pointer": fact.pointer,
	"matching": sort(object.keys(matches)),
	"selected": ids,
	"expected": expected(winners, fact.target),
	"beforeException": prior,
	"result": outcome(applied, prior),
	"applied": applied,
} if {
	matches := matching(fact.target)
	winners := best(matches)
	ids := selected(winners, fact.target)
	prior := before(fact, winners)
	applied := approved(fact, ids, winners, prior)
}

decisions := [decide(fact) | some fact in input.facts]

audit(entry) := {"id": entry.id, "status": "Expired", "level": "Block"} if {
	input.today > entry.expires
} else := {"id": entry.id, "status": "Unused", "level": "Review"} if {
	not entry.target in {fact.target | some fact in input.facts}
} else := {"id": entry.id, "status": "Applied", "level": "Pass"} if {
	entry.id in {decision.applied | some decision in decisions}
} else := {"id": entry.id, "status": "Mismatch", "level": "Review"}

exceptions := [audit(by_id[id]) | some id in sort(object.keys(by_id))]

by_id := {entry.id: entry | some entry in input.policy.exceptions}

empty := [finding("Review", "EmptySource") | count(input.facts) == 0]

used := {id | some decision in decisions; some id in decision.matching}

unused := [finding("Review", concat("", ["Unused:", id])) |
	some id in sort([rule.id | some rule in input.policy.conventions])
	not id in used
]

issues := array.concat(input.issues, array.concat(empty, unused))

duplicate if count({fact.target | some fact in input.facts}) != count(input.facts)

duplicate if count({entry.target | some entry in input.policy.exceptions}) != count(input.policy.exceptions)

levels := ({decision.result.level | some decision in decisions} | {entry.level | some entry in exceptions}) | {issue.level | some issue in issues}

worst := max({0} | {severity[level] | some level in levels})

overall := [name | some name, rank in severity; rank == worst][0]

report := {
	"level": "CheckFailed",
	"decisions": [],
	"exceptions": [],
	"issues": [finding("CheckFailed", "DuplicateIdentity")],
} if {
	duplicate
} else := {"level": overall, "decisions": decisions, "exceptions": exceptions, "issues": issues}
