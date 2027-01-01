namespace Doom;

/// <summary>
/// A linedef with a special.
/// </summary>
[Title( "Line" )]
[Category( "Doom" )]
[Icon( "linear_scale" )]
public sealed class SpecialLine : Component, Component.IPressable, Component.IDamageable
{
	[Property, ReadOnly] public int Index { get; set; }
	[Property, ReadOnly] public int Tag { get; set; }
	[Property, ReadOnly] public LineSpecial Definition { get; set; } = new( 0, LineTrigger.None, false, SectorAction.None );
	internal bool FrontOnly => Definition.Action is SectorAction.Teleport or SectorAction.SilentTeleport or SectorAction.LineTeleport;

	[Property, Hide] public MovableSector Front { get; set; }
	[Property, Hide] public string FrontMaterial { get; set; }
	[Property, Hide] public int FrontSpecial { get; set; }
	[Property, Hide] public Vector2 EntryFloorOffsets { get; set; }
	[Property, Hide] public bool MonstersTelefrag { get; set; }

	/// <summary>The sector behind the line: the one a door used directly opens.</summary>
	[Property, ReadOnly] public MovableSector Back { get; set; }

	/// <summary>The movable sectors with this line's tag, which its special acts on.</summary>
	public IEnumerable<MovableSector> Targets => FindTagged<MovableSector>( MovableSector.TagFor( Tag ) );

	/// <summary>Where a teleport line sends you: the first destination standing in a sector with its tag.</summary>
	public TeleportDestination Destination => FindTagged<TeleportDestination>( TeleportDestination.TagFor( Tag ) ).FirstOrDefault();

	/// <summary>Objects with an object tag, in this line's own map only, so two maps in one scene stay apart.</summary>
	private IEnumerable<T> FindTagged<T>( string tag ) where T : Component
	{
		var root = GameObject.Root;
		return Scene.FindAllWithTag( tag )
			.Where( go => go.Root == root )
			.Select( go => go.GetComponent<T>() )
			.Where( c => c.IsValid() );
	}

	[Property, Hide] public SoundEvent SwitchSound { get; set; }
	[Property, ReadOnly] public string DestinationMap { get; set; }
	[Property, Hide] public SoundEvent ExitSwitchSound { get; set; }

	/// <summary>Line start, world space. The front of the line is on the right going from start to end.</summary>
	[Property, ReadOnly] public Vector3 Start { get; set; }

	[Property, ReadOnly] public Vector3 End { get; set; }

	/// <summary>The switch face on the wall, built as its own model so its texture can flip.</summary>
	[Property, ReadOnly] public SwitchSurface Switch { get; set; }

	/// <summary>A repeatable switch flips back after 35 tics.</summary>
	private const float ButtonTime = 1f;

	private TimeUntil _switchBack;
	private bool _switchPressed;

	private Dictionary<GameObject, bool> _sides, _previousSides;
	private Collider _collider;

	private Vector3 Normal
	{
		get
		{
			var d = (End - Start).WithZ( 0 ).Normal;
			return new Vector3( d.y, -d.x, 0 );
		}
	}

	private bool OnFront( Vector3 position ) => Vector3.Dot( (position - Start).WithZ( 0 ), Normal ) > 0;

	// The map's lines aren't networked objects of their own, a client's or a pasted one is
	private bool FromMap => !GameObject.Network.Active
		|| GameObject.Network.CreatorId == Connection.Host?.Id && GetComponentInParent<MapInstance>( true ).IsValid();

	protected override void OnStart()
	{
		_collider = GetComponent<Collider>();
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;

		if ( _switchPressed && _switchBack )
		{
			_switchPressed = false;
			SetSwitch( false );
			PlaySound( SwitchSound );
		}

		if ( Definition.Trigger != LineTrigger.Walk || !_collider.IsValid() ) return;

		(_previousSides, _sides) = (_sides, _previousSides);
		_sides?.Clear();
		foreach ( var other in _collider.Touching )
		{
			var actor = CrossingActor( other?.GameObject );
			if ( !actor.IsValid() ) continue;
			bool front = OnFront( actor.WorldPosition );
			_sides ??= [];
			if ( !_sides.TryAdd( actor, front ) ) continue;
			if ( _previousSides is not null && _previousSides.TryGetValue( actor, out bool wasFront ) && wasFront != front )
				Cross( actor, wasFront );
			if ( !IsValid ) return;
		}
	}

	/// <summary>Walk specials are cleared as soon as they fire, whatever they did.</summary>
	private void Cross( GameObject actor, bool fromFront )
	{
		if ( FrontOnly && !fromFront ) return;

		if ( !Fire( actor ) && (LineSpecials.IsGeneralized( Definition.Id ) || Definition.Action is SectorAction.Exit or SectorAction.SecretExit or SectorAction.SilentTeleport or SectorAction.LineTeleport) ) return;

		if ( !Definition.Repeat )
			GameObject.Destroy();
	}

	/// <summary>Switches are only used up if they did something.</summary>
	private bool Use( GameObject user )
	{
		if ( !Fire( user ) ) return false;

		if ( Definition.Trigger != LineTrigger.Push )
			PressSwitch();

		// The switch face is its own object, so it keeps its flipped texture after this line is gone.
		if ( !Definition.Repeat )
			GameObject.Destroy();

		return true;
	}

	/// <summary>Flip the texture and click. Repeatable switches flip back after a second.</summary>
	private void PressSwitch()
	{
		PlaySound( Definition.Action is SectorAction.Exit or SectorAction.SecretExit ? ExitSwitchSound : SwitchSound );

		if ( _switchPressed ) return;

		SetSwitch( true );

		if ( Definition.Repeat )
		{
			_switchPressed = true;
			_switchBack = ButtonTime;
		}
	}

	private void SetSwitch( bool pressed )
	{
		if ( Switch.IsValid() ) Switch.Pressed = pressed;
	}

	private void PlaySound( SoundEvent sound )
	{
		if ( sound is null ) return;
		MapAudio.Play( sound, Switch.IsValid() ? Switch.WorldPosition : WorldPosition );
	}

	/// <summary>
	/// Runs the special. Returns true if anything started, which is what decides whether a
	/// once-only switch is used up.
	/// </summary>
	private bool Fire( GameObject activator )
	{
		if ( !FromMap ) return false;
		if ( Definition.Key != Keys.None && !(activator.IsValid() && activator.GetComponent<KeyRing>() is { } ring && ring.Opens( Definition.Id, Definition.Key )) ) return false;
		bool started = Run( Definition.Action, activator );
		if ( Definition.Secondary != SectorAction.None && (!Definition.SecondaryIfIdle || !started) )
			started |= Run( Definition.Secondary, activator );
		return started;
	}

	private bool Run( SectorAction action, GameObject activator )
	{
		if ( action == SectorAction.GeneralizedStairs )
		{
			var stairs = new SectorMoves.Stairs( Definition.Amount );
			bool moved = false;
			foreach ( var chain in GetComponents<Staircase>() ) moved |= chain.Move( stairs );
			if ( moved && Definition.Repeat ) Definition = Definition with { Amount = Definition.Amount ^ 256 };
			return moved;
		}
		if ( Definition.Trigger == LineTrigger.Push )
			return Back.IsValid() && (LineSpecials.IsGeneralized( Definition.Id ) ? Back.Start( action, Definition.Amount, Front, FrontMaterial, FrontSpecial ) : Back.UseDoor( action, Definition.Repeat, activator ));

		switch ( action )
		{
			case SectorAction.Teleport or SectorAction.SilentTeleport or SectorAction.LineTeleport:
				return Teleport( activator, action );

			case SectorAction.Exit or SectorAction.SecretExit:
				return EpisodeEnding.Exit( this, DestinationMap, secret: action == SectorAction.SecretExit );

			case SectorAction.LightTurnOn or SectorAction.LightTurnOff or SectorAction.LightStartStrobing:
				return GetComponentInParent<MapLights>()?.Trigger( Tag, action, Definition.Amount ) == true;

			case SectorAction.ScrollWall:
				return false;
		}

		var targets = Targets.ToArray();

		// Crushers and perpetual lifts that were stopped resume before anything new starts.
		bool started = action switch
		{
			SectorAction.CeilingCrushAndRaise or SectorAction.CeilingFastCrushAndRaise or SectorAction.CeilingSilentCrushAndRaise
				=> targets.Aggregate( false, ( any, s ) => s.ResumeCrusher() | any ),
			SectorAction.PlatPerpetualRaise
				=> targets.Aggregate( false, ( any, s ) => s.ResumePlat() | any ),
			_ => false
		};

		foreach ( var sector in targets )
			started |= sector.Start( action, Definition.Amount, Front, FrontMaterial, FrontSpecial );

		return started;
	}

	/// <summary>To the destination, facing its angle.</summary>
	private bool Teleport( GameObject activator, SectorAction action )
	{
		if ( !activator.IsValid() ) return false;
		var player = activator.GetComponent<PlayerController>();
		var silent = action != SectorAction.Teleport;
		TeleportDestination destination = null;
		Vector3 point;
		var turn = Rotation.Identity;
		if ( action == SectorAction.LineTeleport )
		{
			var exit = GetComponent<LineTeleportExit>();
			if ( !exit.IsValid() || !exit.Resolve( this, activator.WorldPosition, player.IsValid(), out point, out turn ) ) return false;
		}
		else
		{
			destination = Destination;
			if ( !destination.IsValid() ) return false;
			point = destination.WorldPosition;
			if ( silent ) turn = Rotation.FromYaw( (End - Start).EulerAngles.yaw - destination.WorldRotation.Yaw() + 90f );
		}
		if ( silent )
		{
			float front = Front.IsValid() ? Front.FloorHeight * Front.Scale : WorldPosition.z + EntryFloorOffsets.x;
			float back = Back.IsValid() ? Back.FloorHeight * Back.Scale : WorldPosition.z + EntryFloorOffsets.y;
			point.z += activator.WorldPosition.z - System.MathF.Max( front, back );
		}
		if ( player.IsValid() )
		{
			var half = new Vector3( player.BodyRadius, player.BodyRadius, 0 );
			TeleportDestination.Clear( activator, new BBox( point - half, point + half + Vector3.Up * player.CurrentHeight ), true );
		}
		else if ( activator.GetComponent<BoxCollider>() is { } hull )
		{
			var local = Monster.Hull( hull );
			if ( !TeleportDestination.Clear( activator, new BBox( point + local.Mins, point + local.Maxs ), MonstersTelefrag ) ) return false;
		}
		if ( !silent ) destination.PlayEffects( activator.WorldPosition );

		var facing = silent ? turn * activator.WorldRotation : destination.WorldRotation;
		if ( player.IsValid() ) player.EyeAngles = silent ? (turn * player.EyeAngles.ToRotation()).Angles() : facing.Angles();
		else activator.WorldRotation = facing;
		activator.WorldPosition = point;
		var body = player.IsValid() ? player.Body : activator.GetComponent<Rigidbody>();
		if ( body.IsValid() ) body.Velocity = silent ? turn * body.Velocity : Vector3.Zero;
		if ( activator.GetComponent<NavMeshAgent>() is { } agent ) agent.SetAgentPosition( point );

		activator.Transform.ClearInterpolation();
		return true;
	}

	private GameObject CrossingActor( GameObject other )
	{
		if ( !other.IsValid() ) return null;
		if ( PlayerOf( other ) is { } player ) return Definition.Id is 125 or 126 or (>= 264 and <= 269) ? null : player;
		return Definition.Monsters ? other.GetComponentInParent<Monster>()?.GameObject : null;
	}

	private static GameObject PlayerOf( GameObject other )
	{
		if ( !other.IsValid() ) return null;

		var controller = other.GetComponentInParent<PlayerController>();
		if ( controller.IsValid() ) return controller.GameObject;

		return other.Tags.Has( "player" ) ? other : null;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> Definition.Trigger is LineTrigger.Use or LineTrigger.Push ? new IPressable.Tooltip( "Use", "touch_app", null ) : null;

	private bool CanUseFrom( GameObject user ) => user.IsValid() && Definition.Trigger is (LineTrigger.Use or LineTrigger.Push) && OnFront( user.WorldPosition );

	bool IPressable.CanPress( IPressable.Event e ) => !_switchPressed && e.Source.IsValid() && CanUseFrom( PlayerOf( e.Source.GameObject ) );

	bool IPressable.Press( IPressable.Event e )
	{
		var user = e.Source.IsValid() ? PlayerOf( e.Source.GameObject ) : null;
		if ( !CanUseFrom( user ) ) return false;
		if ( Networking.IsHost ) return Use( user );
		RequestUse( user );
		return true;
	}

	[Rpc.Host]
	private void RequestUse( GameObject user )
	{
		if ( !CanUseFrom( user ) || user.Network.Owner != Rpc.Caller ) return;
		var player = user.GetComponent<PlayerController>();
		if ( !player.IsValid() || !_collider.IsValid() ) return;
		var point = _collider.FindClosestPoint( player.EyePosition );
		if ( point.Distance( player.EyePosition ) > player.ReachLength ) return;
		if ( Scene.Trace.Ray( player.EyePosition, point ).IgnoreGameObjectHierarchy( user ).WithoutTags( "trigger" ).Run() is { Hit: true } hit && hit.GameObject != GameObject ) return;
		Use( user );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Definition.Trigger != LineTrigger.Shoot || !damage.Attacker.IsValid() || !OnFront( damage.Origin ) ) return;
		var player = PlayerOf( damage.Attacker );
		if ( !player.IsValid() && (!Definition.Monsters || (LineSpecials.IsGeneralized( Definition.Id ) && !damage.Attacker.GetComponentInParent<Monster>().IsValid())) ) return;
		Use( player ?? damage.Attacker );
	}
}
