using System.Globalization;

namespace Source1;

/// <summary>A named Source keyframe can release several spans, including at the end of a chain.</summary>
[Hide]
public sealed class SourceCableKnot : Component, IMapInput, Component.INetworkListener, Component.IDamageable
{
	[Property] public bool Breakable { get; set; }
	[Property] public SourceMapCable Outgoing { get; set; }
	[Property] public SourceCableKnot Next { get; set; }
	[Property] public List<SourceMapCable> Incoming { get; set; } = [];
	bool broken;
	float? scrollSpeed;

	public void OnDamage( in DamageInfo hit )
	{
		if ( Networking.IsHost && Breakable && !broken && hit.Damage > 0 ) Break();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void Break()
	{
		broken = true;
		if ( Outgoing.IsValid() ) Outgoing.StartReleased = true;
		foreach ( var cable in Incoming )
			if ( cable.IsValid() ) cable.EndReleased = true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void SetScrollSpeed( float speed )
	{
		scrollSpeed = speed;
		var line = Outgoing.IsValid() ? Outgoing.GetComponent<LineRenderer>() : null;
		if ( line.IsValid() ) line.Texturing = line.Texturing with { Scroll = speed };
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void SetForce( Vector3 force )
	{
		if ( Application.IsDedicatedServer || !float.IsFinite( force.LengthSquared ) ) return;
		var visited = new HashSet<SourceCableKnot>();
		for ( var knot = this; knot.IsValid() && visited.Add( knot ); knot = knot.Next )
		{
			if ( !knot.Outgoing.IsValid() ) break;
			knot.Outgoing.SetImpulse( force );
		}
	}

	void INetworkListener.OnActive( Connection channel )
	{
		if ( !broken && !scrollSpeed.HasValue ) return;
		using var recipient = Rpc.FilterInclude( channel );
		if ( broken ) Break();
		if ( scrollSpeed is float speed ) SetScrollSpeed( speed );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		if ( string.Equals( input, "Break", System.StringComparison.OrdinalIgnoreCase ) )
			return this.Call( nameof( Break ) );
		if ( string.Equals( input, "SetForce", System.StringComparison.OrdinalIgnoreCase ) && Vector3.TryParse( parameter, out var force ) )
			return this.Call( nameof( SetForce ), new Doo.LiteralExpression { LiteralValue = force } );
		if ( string.Equals( input, "SetScrollSpeed", System.StringComparison.OrdinalIgnoreCase )
			&& float.TryParse( parameter, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed ) && float.IsFinite( speed ) )
			return this.Call( nameof( SetScrollSpeed ), new Doo.LiteralExpression { LiteralValue = speed } );
		return null;
	}
}
