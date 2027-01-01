using System;
using Source1.Portal;
using Source1.Portals;

namespace Source1.Portal2;

/// <summary>Projects a solid light bridge or a reversible transport field through linked portals.</summary>
[Title( "Portal Projector" )]
public sealed partial class FieldProjector : Device, IMapInput
{
	[Property] public SkinnedModelRenderer Emitter { get; set; }
	public bool Funnel => Emitter.IsValid();
	[Property, Sync( SyncFlags.FromHost )] public bool Powered { get; set; } = true;
	[Property, Sync( SyncFlags.FromHost )] public float Speed { get; set; } = 250;

	protected override IPressable.Tooltip Prompt => new( !Powered ? "Enable" : Funnel && Speed > 0 ? "Reverse" : "Disable", "power_settings_new", null );

	protected override void Use()
	{
		if ( !Powered )
		{
			Speed = MathF.Abs( Speed );
			Powered = true;
		}
		else if ( Funnel && Speed > 0 ) Speed = -Speed;
		else Powered = false;
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enable" or "disable" => this.Call( nameof( SetPower ), new Doo.LiteralExpression { LiteralValue = input.Equals( "enable", StringComparison.OrdinalIgnoreCase ) } ),
		"toggle" => this.Call( nameof( Toggle ) ),
		"setlinearforce" when float.TryParse( parameter, System.Globalization.CultureInfo.InvariantCulture, out var force ) =>
			this.Call( nameof( SetForce ), new Doo.LiteralExpression { LiteralValue = force } ),
		_ => null
	};

	public void Toggle() => SetPower( !Powered );
	public void SetPower( bool on ) => Powered = on;
	public void SetForce( float speed ) => Speed = speed;

	const float Range = 16384;
	const float Radius = 60;
	readonly List<BoxCollider> _segments = [];
	readonly List<Collider> _contacts = [];
	readonly HashSet<Rigidbody> _moved = [];

	protected override void OnFixedUpdate()
	{
		if ( !Powered )
		{
			Trim( 0 );
			return;
		}

		_moved.Clear();
		var pose = WorldTransform.WithScale( 1 );
		var remaining = Range;
		var count = 0;
		while ( count < 16 && remaining > 1 )
		{
			var ray = new Ray( pose.Position, pose.Rotation.Forward );
			// Wall-mounted projectors start exactly on a solid plane. Keep the visible
			// start there, but trace from just outside the supporting surface.
			var trace = Scene.Trace.Ray( ray.Position + ray.Forward * 0.125f, ray.Position + ray.Forward * remaining )
				.IgnoreGameObjectHierarchy( GameObject )
				.IgnoreDynamic().WithoutTags( "trigger", "player" );
			foreach ( var existing in _segments )
				if ( existing.IsValid() ) trace = trace.IgnoreGameObject( existing.GameObject );
			var hit = trace.Run();
			var length = hit.Hit ? ray.Position.Distance( hit.EndPosition ) : remaining;

			PortalSurface entry = null;
			foreach ( var portal in Scene.GetAllComponents<PortalSurface>() )
			{
				if ( !portal.Intersects( ray, length, out var distance ) ) continue;
				entry = portal;
				length = distance;
			}

			if ( hit.StartedSolid || length < 0.1f ) break;
			if ( count == _segments.Count ) _segments.Add( CreateSegment() );
			else if ( !_segments[count].IsValid() ) _segments[count] = CreateSegment();
			var segment = _segments[count++];
			var size = new Vector3( length, Funnel ? Radius * 2 : 64, Funnel ? Radius * 2 : 2 );
			var center = pose.WithPosition( ray.Position + ray.Forward * (length * 0.5f) ).WithScale( size );
			if ( !segment.GameObject.Enabled || segment.WorldTransform != center )
			{
				segment.WorldTransform = center;
				if ( !Application.IsDedicatedServer ) segment.GetComponent<ModelRenderer>( true ).Attributes.Set( "Length", length );
				segment.GameObject.Enabled = true;
			}
			if ( Funnel ) Transport( segment );
			if ( entry is null ) break;

			pose = entry.Through( pose.WithPosition( ray.Position + ray.Forward * length ) );
			remaining -= length;
		}

		Trim( count );
	}

	BoxCollider CreateSegment()
	{
		var go = new GameObject( false, Funnel ? "Excursion Funnel" : "Hard Light Bridge" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var box = go.AddComponent<BoxCollider>();
		box.Scale = Vector3.One;
		box.IsTrigger = Funnel;
		if ( !Application.IsDedicatedServer ) AddVisual( go );
		return box;
	}

	void Transport( BoxCollider field )
	{
		var axis = field.WorldRotation.Forward;
		_contacts.Clear();
		field.GetTouching( _contacts );
		foreach ( var collider in _contacts )
		{
			var body = collider.Rigidbody;
			if ( !body.IsValid() || body.IsProxy || !body.MotionEnabled || body.GameObject == GameObject ) continue;
			var delta = field.WorldPosition - body.WorldTransform.PointToWorld( body.MassCenter );
			var radial = delta - axis * Vector3.Dot( axis, delta );
			if ( radial.LengthSquared > Radius * Radius || !_moved.Add( body ) ) continue;

			var desired = axis * Speed + (radial * 4).ClampLength( 160 );
			if ( body.GetComponent<PlayerController>() is { } player )
			{
				var wish = player.WishVelocity;
				desired += wish - axis * Vector3.Dot( axis, wish );
			}
			body.Velocity += (desired - body.Velocity).ClampLength( 1600 * Time.Delta );
			if ( body.Gravity ) body.Velocity -= Scene.PhysicsWorld.Gravity * (Time.Delta * body.GravityScale);
		}
	}

	void Trim( int count )
	{
		while ( _segments.Count > count )
		{
			var last = _segments[^1];
			if ( last.IsValid() ) last.GameObject.Destroy();
			_segments.RemoveAt( _segments.Count - 1 );
		}
	}

	protected override void OnDisabled()
	{
		Trim( 0 );
		_hum?.Stop();
		if ( Funnel ) Emitter.PlaybackRate = 0;
		_lit = false;
		_contacts.Clear();
		_moved.Clear();
	}
}
