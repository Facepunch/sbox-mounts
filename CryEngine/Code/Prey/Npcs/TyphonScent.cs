using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>What Mimics and Weavers know of the dead around them. Host only.</summary>
public sealed partial class Typhon : Component.IDamageable.IEvents
{
	/// <summary>Seconds after which s&box's sandbox takes someone dead away, unless it's told to keep them.</summary>
	const float Rots = 30;

	/// <summary>When those it has been around for have died.</summary>
	readonly Dictionary<GameObject, TimeSince> dead = new();

	TimeUntil sniffs;

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( !Networking.IsHost || !death.Ragdoll.IsValid() )
			return;
		foreach ( var gone in dead.Keys.Where( x => !x.IsValid() ).ToArray() )
			dead.Remove( gone );
		dead[death.Ragdoll] = 0;
	}

	/// <summary>Whether they'd be taken away before it has gone there and done what it does. One that's still there after that time stays.</summary>
	bool TooLate( GameObject body, float far )
		=> dead.TryGetValue( body, out var since ) && since < Rots + 1 && since + far / (3.5f * Space.Metre) + 7.5f > Rots;

	/// <summary>It doesn't stroll on while there's someone dead to make more of its kind from.</summary>
	void Sniff()
	{
		if ( !sniffs )
			return;
		sniffs = 1;
		if ( Playable || Airborne || Nulled || Stuck || ActiveSchedule is not (TyphonIdleSchedule or TyphonProwlSchedule or WanderSchedule) )
			return;
		if ( WouldRaise() is not null || WouldFeed() is not null )
			EndCurrentSchedule();
	}

	GameObject WouldRaise()
		=> nextRaise && Kind.Moves.FirstOrDefault( x => x.Kind == MoveKind.Raise ) is { } raise && Rested( raise ) && CanNow( raise ) ? BodyNear( WorldPosition, 20 * Space.Metre ) : null;

	GameObject WouldFeed()
		=> Kind.Mimics && nextFeed && Disguise is null && Kind.Find( "feed" ) is not null && Mimics( Scene ) < MostMimics ? BodyNear( WorldPosition, Smells * Space.Metre ) : null;
}
