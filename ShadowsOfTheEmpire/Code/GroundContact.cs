using Sandbox;

namespace ShadowsOfTheEmpire;

// Host-only, one expiring observation per recipient. Never forward another
// unit's report. Keep the identity solely for validation and reacquisition.
internal struct GroundContact
{
	internal Component Enemy;
	internal Vector3 Point;
	internal Component Sender { get; private set; }
	float until;

	internal static bool Participant( Component unit ) => unit.IsValid() && unit.Active && unit switch
	{
		EchoCombat { Standalone: true, Beast: false, Health: > 0 } troop => Aligned( troop ),
		EchoTripod { MapPlaced: false, Health: > 0 } gun => Aligned( gun ),
		EchoWalker { Standalone: true, Health: > 0, State: not (3 or 4), Orders: not null } or
		HothWalker { Standalone: true, Health: > 0, Orders: not null } => !unit.Tags.Has( "xizor" ),
		MountedNpc { CombatReady: true } npc when npc is ISupportRadio { RadioRange: > 0 } =>
			Aligned( npc ),
		_ => false
	};

	static bool Aligned( MountedNpc npc ) => npc.Tags.Has( "xizor" )
		? npc.Faction == "xizor" : npc.Faction == "imperial" && npc.Tags.Has( "imperial" );

	internal static bool Allies( Component a, Component b ) =>
		a != b && Participant( a ) && Participant( b ) && a.Scene == b.Scene &&
		a.Tags.Has( "xizor" ) == b.Tags.Has( "xizor" );

	internal bool Current( Component unit )
	{
		if ( Time.Now < until && Allies( Sender, unit ) && ImperialTargets.Hostile( Enemy, unit ) &&
			ImperialTargets.Hostile( Enemy, Sender ) ) return true;
		this = default;
		return false;
	}

	// Called only after a direct sight trace. Use the existing scene membership
	// so a heavy without an EchoEncounter can still communicate with infantry.
	internal static void Send( Component from, Component enemy, Vector3 point )
	{
		if ( !Networking.IsHost || !Participant( from ) || !ImperialTargets.Hostile( enemy, from ) ) return;
		var report = new GroundContact { Sender = from, Enemy = enemy, Point = point, until = Time.Now + 4 };
		float reach = from is ISupportRadio radio ? radio.RadioRange : 1800;
		bool Nearby( Component unit )
		{
			float range = unit is ISupportRadio peer && peer.RadioRange > reach ? peer.RadioRange : reach;
			return (unit.WorldPosition - from.WorldPosition).LengthSquared <= range * range &&
				Allies( from, unit ) && ImperialTargets.Hostile( enemy, unit );
		}
		foreach ( var unit in from.Scene.GetAllComponents<MountedNpc>() )
		{
			if ( unit is EchoCombat troop && Nearby( troop ) ) troop.Receive( report );
			else if ( unit is EchoTripod gun && Nearby( gun ) ) gun.CheckContact( report );
			else if ( unit is ISupportRadio receiver && Nearby( unit ) ) receiver.ReceiveReport( report );
		}
		if ( from.Tags.Has( "xizor" ) ) return;
		if ( from is EchoWalker or HothWalker ) return; // WalkerOrders already informs its own group.
		foreach ( var scout in from.Scene.GetAllComponents<EchoWalker>() )
			if ( Nearby( scout ) ) scout.Orders.Receive( report );
		foreach ( var heavy in from.Scene.GetAllComponents<HothWalker>() )
			if ( Nearby( heavy ) ) heavy.Orders.Receive( report );
	}
}

// Only explicit spawn-menu adapters opt in. Mission flight actors have no radio.
internal interface ISupportRadio
{
	float RadioRange { get; }
	void ReceiveReport( GroundContact report );
}

internal struct SupportRadio
{
	internal GroundContact Contact;
	float nextSend;

	internal void Receive( Component owner, GroundContact incoming )
	{
		// Do not oscillate between unrelated fights on every sensor update.
		if ( Contact.Current( owner ) && Contact.Sender != incoming.Sender &&
			(Contact.Enemy != incoming.Enemy || (Contact.Sender.WorldPosition - owner.WorldPosition).LengthSquared <
				(incoming.Sender.WorldPosition - owner.WorldPosition).LengthSquared) ) return;
		Contact = incoming;
	}

	// Scanners already traced this observation. Probes can keep a lock between
	// scans, so recheck their line of sight at transmission time.
	internal void Broadcast( Component owner, Component seen, bool recheck = false )
	{
		if ( Time.Now < nextSend || !seen.IsValid() ) return;
		nextSend = Time.Now + .75f;
		var point = ImperialTargets.Center( seen );
		if ( recheck && !EchoPursuit.Clear( owner, owner.WorldPosition, seen, point ) ) return;
		GroundContact.Send( owner, seen, point );
	}
}
