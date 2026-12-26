using System;

namespace Source1.Portals;

/// <summary>
/// Either the player or the held object can cross first.
/// </summary>
public sealed partial class PortalSurface
{
	/// <summary>How much closer a target through a portal must be before a held object switches to it.</summary>
	const float HoldSwitchMargin = 16;

	/// <summary>The farthest a held object can be from its carry target and still be thought of as through a portal.</summary>
	const float HoldThroughReach = 256;

	sealed class HeldThrough { public PortalSurface Portal; }

	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameObject, HeldThrough> HeldSides = new();

	/// <summary>
	/// The carry target for <paramref name="held"/>, moved through a portal when the object is on the other side of
	/// one from whoever holds it. <paramref name="target"/> is where the holder would carry it without portals and
	/// <paramref name="current"/> is where the object is now.
	/// </summary>
	public static Transform CarryTarget( GameObject held, Transform target, Vector3 current )
	{
		if ( !held.IsValid() || held.Scene is not { } scene ) return target;
		var side = HeldSides.GetOrCreateValue( held );
		var chosen = side.Portal is { IsValid: true, Active: true, IsLinked: true } ? side.Portal : null;
		var best = chosen is null ? target.Position.Distance( current ) : chosen.Through( target ).Position.Distance( current );

		var direct = target.Position.Distance( current );
		if ( chosen is not null && direct + HoldSwitchMargin < best )
		{
			chosen = null;
			best = direct;
		}
		foreach ( var portal in scene.GetAllComponents<PortalSurface>() )
		{
			if ( portal == chosen || !portal.Active || !portal.IsLinked ) continue;
			var through = portal.Through( target ).Position;
			// The target has to be in front of this portal, the way into it, for the object to be through it.
			if ( Vector3.Dot( target.Position - portal.WorldPosition, portal.WorldRotation.Forward ) > HoldThroughReach ) continue;
			var distance = through.Distance( current );
			if ( distance > HoldThroughReach || distance + HoldSwitchMargin >= best ) continue;
			chosen = portal;
			best = distance;
		}
		side.Portal = chosen;
		return chosen is null ? target : chosen.Through( target );
	}
}
