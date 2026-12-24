using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// One of the game's loose things: boxes, benches, drums, tables. It rests until something hits it. Some come apart when
/// they're hit hard, into other props, as the game has them (the callbacks of the behaviour rows at 0x01351F40).
/// </summary>
public sealed class CrazyTaxiProp : Component, Component.ICollisionListener, Component.IDamageable.IEvents
{
	[Property] public int Stage { get; set; }
	/// <summary>Its kind and look, as in objDC.</summary>
	[Property] public int Type { get; set; }
	[Property] public int Variant { get; set; }
	[RequireComponent] public Rigidbody Body { get; set; }

	const float Tick = Conv.Scale * 60;
	/// <summary>How the upper pieces of the steps lie, about the game's Z.</summary>
	const float Lean = 0xE0B7 / 65536f * 2 * MathF.PI;
	Vector3 _was;
	bool _hit;

	/// <summary>Makes an object one of the game's props: its look, its shape, its weight and how it falls.</summary>
	internal static void Dress( CrazyTaxiMount host, GameObject go, int stage, int type, int variant )
	{
		var model = host.LoadAt( host.Exe.ObjectModel( type, variant ), stage );
		go.GetOrAddComponent<ModelRenderer>().Model = model;
		var collider = go.GetOrAddComponent<ModelCollider>();
		collider.Model = model;
		// It keeps 0.6 of its speed off the ground (0x005A0928, less the 1 that stops it)
		collider.Elasticity = 0.6f;
		// What it's made of, without that changing how it slides
		collider.Surface = Surface.FindByName( Props.Surface( type ) );
		collider.Friction = 0.8f;
		// At rest until something hits it, as in the game (FUN_005256F0). Its fall is the game's: 1/6 of a unit a tick
		// each tick, keeping 0.98 of its speed and 0.96 of its spin
		var body = go.GetOrAddComponent<Rigidbody>();
		body.MassOverride = host.Exe.ObjectMass( type );
		body.GravityScale = 3600 / 6f * Conv.Scale / 800;
		body.LinearDamping = 0.02f * 60;
		body.AngularDamping = 0.04f * 60;
		// Hurt does that
		body.EnableImpactDamage = false;
		var prop = go.GetOrAddComponent<CrazyTaxiProp>();
		(prop.Stage, prop.Type, prop.Variant) = (stage, type, variant);
	}

	/// <summary>A hard hit, in game units a tick: what breaks props, and what sounds at full volume.</summary>
	const float Hard = 2;
	SoundHandle _sound;
	float _sounded = -1, _volume, _knock;
	TimeSince _made;

	/// <summary>
	/// What it sounds like when it hits something or is hit: wood, or glass for phone booths and their signs. The game only has the taxi
	/// running into things, always at one volume. Here props are also carried, thrown and dropped, so any knock counts, and is
	/// as loud as it's hard.
	/// </summary>
	void Sound( Sandbox.Collision collision )
	{
		var other = collision.Other.GameObject;
		// Pieces that have just come out of a stack lie in each other and in what's left of it
		if ( Scene.IsEditor || _made < 0.1f || !other.IsValid() ) return;
		// Cars only nudge what's in their way, as in the game
		if ( other.GetComponent<CrazyTaxiBumper>().IsValid() && Body.Velocity.Length < Hard * 0.05f * Tick ) return;
		// Of two props one speaks
		if ( other.GetComponent<CrazyTaxiProp>() is { } prop && prop.IsValid() && prop.GameObject.Id.CompareTo( GameObject.Id ) > 0 ) return;
		float volume = MathF.Min( MathF.Abs( collision.Contact.NormalSpeed ) / (Hard * Tick), 1 );
		// Not for a touch
		if ( volume >= 0.05f ) _knock = MathF.Max( _knock, volume );
	}

	/// <summary>The loudest knock since the last time: one may touch several of its parts.</summary>
	void Knock()
	{
		float volume = _knock;
		_knock = 0;
		// Not over a louder one of a moment ago
		if ( volume <= 0 || Time.Now - _sounded < 0.15f && volume <= _volume || CrazyTaxiMount.Current is not { } host ) return;
		if ( host.Exe.ObjectModel( Type, Variant ) == 0x0C5E0600 ) return;
		if ( Effects.Play( Scene, host.Exe.ObjectSound( Type ), WorldPosition, volume: volume ) is not { } sound ) return;
		(_sounded, _volume) = (Time.Now, volume);
		_sound?.Stop();
		_sound = sound;
	}

	/// <summary>Whether this is, or is part of, something someone sits in, or who sits there.</summary>
	static bool Driven( GameObject go )
	{
		if ( go.GetComponentInParent<PlayerController>( true ) is { } sitter && sitter.IsValid() )
			return sitter.GameObject.Parent.IsValid() && sitter.GameObject.Parent.GetComponentInParent<Rigidbody>( true ).IsValid();
		return go.GetComponentInParent<Rigidbody>( true ) is { } body && body.IsValid() && body.GetComponentInChildren<PlayerController>( true ).IsValid();
	}

	/// <summary>
	/// A fast one hurts whoever it hits as any body in s&box does (Rigidbody.HandleImpactDamage), but not vehicles with someone in
	/// them: driving through these is what they're for.
	/// </summary>
	void Hurt( Sandbox.Collision collision )
	{
		const float Fast = 500;
		float speed = collision.Contact.NormalSpeed;
		if ( Scene.IsEditor || IsProxy || speed <= Fast || collision.Other.GameObject is not { } other || !other.IsValid() ) return;
		if ( other.GetComponentInParent<IDamageable>() is not { } hurt || Driven( other ) ) return;
		var damage = new DamageInfo( speed / Fast * Body.Mass / 10 * 1.2f, GameObject, GameObject ) { Position = collision.Contact.Point, Shape = collision.Other.Shape };
		damage.Tags.Add( "impact" );
		hurt.OnDamage( damage );
	}

	/// <summary>s&box's own vehicles hurt their driver by how hard a hit slows them. Not for one of these.</summary>
	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent e )
	{
		if ( e.DamageInfo is not { } damage || !damage.Tags.Has( "crush" ) && !damage.Tags.Has( "impact" ) || !e.Victim.IsValid() || !Body.IsValid() ) return;
		if ( damage.Attacker != GameObject && !Body.GetWorldBounds().Grow( 8 ).Contains( damage.Position ) || !Driven( e.Victim ) ) return;
		e.Cancelled = true;
	}

	void ICollisionListener.OnCollisionStart( Sandbox.Collision collision )
	{
		Sound( collision );
		Hurt( collision );
		// Stacks come down at a touch; not someone's on foot, though, whom the game doesn't have
		if ( Type is 8 or 14 && collision.Other.Body is { MotionEnabled: true } && !collision.Other.GameObject.Root.GetComponentInChildren<PlayerController>().IsValid() ) _hit = true;
	}

	protected override void OnStart()
	{
		_made = 0;
		// It has the game's sound for that
		if ( Body.IsValid() && Body.PhysicsBody is { } physics && physics.IsValid() ) physics.EnableCollisionSounds = false;
		// A body that starts asleep weighs 1000 until its weight is set again
		if ( !Body.IsValid() || Body.MassOverride <= 0 ) return;
		float mass = Body.MassOverride;
		Body.MassOverride = 0;
		Body.MassOverride = mass;
	}

	protected override void OnFixedUpdate()
	{
		if ( _knock > 0 ) Knock();
		if ( Type is not (6 or 8 or 10 or 11 or 14 or 15 or 16 or 17) || !Body.IsValid() || Body.Sleeping ) return;
		var change = Body.Velocity - _was;
		_was = Body.Velocity;
		if ( Type == 17 ) { Pin( change.Length / Tick ); return; }
		// Hard is a change of 2 units a tick; a parasol comes off its table when that leans, too
		if ( _hit || change.Length > Hard * Tick || Type == 10 && WorldRotation.Up.z < 0.7f ) Break( change );
	}

	bool _down;

	/// <summary>A bowling pin counts as down once it's knocked by 2 units a tick or leans, and sounds by how hard that was (FUN_004ABBB0).</summary>
	void Pin( float change )
	{
		if ( _down || change <= 2 && WorldRotation.Up.z >= 0.7f ) return;
		_down = true;
		Effects.Play( Scene, change > 5 ? 0x000FA9u : 0x030FA9u, WorldPosition, volume: (change / Hard).Clamp( 0.2f, 1 ) );
	}

	/// <summary>Comes apart.</summary>
	public void Break( Vector3 change = default )
	{
		if ( CrazyTaxiMount.Current is not { } host ) return;
		var exe = host.Exe;
		switch ( Type )
		{
			// A sandwich board, into its two sides
			case 6:
				Piece( 21, Variant, new Vector3( 0, 0, 1.8f ), Rotation.Identity );
				Piece( 21, Variant, new Vector3( 0, 0, -1.8f ), Rotation.FromYaw( 180 ) );
				GameObject.Destroy();
				break;
			// Stacks of boxes and of drums
			case 8:
				for ( int i = 0; i < (Variant > 2 ? 8 : 3); i++ ) Listed( 0, 0x013525A0 + (uint)(16 * (8 * Variant + i)) );
				GameObject.Destroy();
				break;
			case 14:
				for ( int i = 0; i < 4 + 2 * Variant; i++ ) Listed( 13, 0x01352820 + (uint)(16 * (8 * Variant + i)) );
				GameObject.Destroy();
				break;
			// A table and its parasol
			case 10:
				Piece( 2, 0, new Vector3( 0, -8, 0 ), Rotation.Identity );
				Become( 7, new Vector3( 0, 11, 0 ) );
				break;
			// A phone booth and its sign, dented on the side it was hit
			case 11:
				Piece( 22, 0, new Vector3( 0, 12, 0 ), Rotation.Identity );
				Become( Vector3.Dot( change, WorldRotation * Conv.Direction( new Vector3( 1, 0, 0 ) ) ) > 0 ? 23 : 24, Vector3.Zero );
				break;
			// A box on its stand
			case 15:
				Piece( 25, 0, new Vector3( 0, 8, 0 ), Rotation.Identity );
				Become( 26, new Vector3( 0, -8, 0 ) );
				break;
			// Steps, all over the place
			case 16:
				for ( int i = 0; i < 8; i++ )
				{
					uint at = 0x013529A0 + (uint)(16 * i);
					var turn = i > 3 ? Rotation.LookAt( Vector3.Forward, Conv.Direction( new Vector3( -MathF.Sin( Lean ), MathF.Cos( Lean ), 0 ) ) ) * Conv.ObjectRotation( (int)exe.ReadU32( at + 12 ), 0 ) : Rotation.Identity;
					var piece = Piece( 27, 0, exe.ReadVector( at ), turn );
					piece.Velocity += new Vector3( Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ) ) * Tick;
				}
				GameObject.Destroy();
				break;
		}

		void Listed( int type, uint at ) => Piece( type, 0, exe.ReadVector( at ), Conv.ObjectRotation( type == 0 ? (int)exe.ReadU32( at + 12 ) : 0, 0 ) );

		Rigidbody Piece( int type, int variant, Vector3 at, Rotation turn )
		{
			var go = new GameObject( GameObject.Parent, true, $"object_{type}_{variant}" );
			go.WorldPosition = WorldPosition + WorldRotation * Conv.Position( at );
			go.WorldRotation = WorldRotation * turn;
			Dress( host, go, Stage, type, variant );
			var body = go.GetComponent<Rigidbody>();
			body.Velocity = Body.Velocity;
			body.AngularVelocity = Body.AngularVelocity;
			return body;
		}

		void Become( int type, Vector3 move )
		{
			WorldPosition += WorldRotation * Conv.Position( move );
			Dress( host, GameObject, Stage, type, 0 );
		}
	}
}
