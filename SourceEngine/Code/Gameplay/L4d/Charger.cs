using Sandbox.Npcs;

namespace Source1.L4d;

[Title( "L4D2 Charger" ), Category( "Left 4 Dead" )]
public sealed class Charger : SpecialInfected
{
	private protected override bool Shoved( Vector3 away, bool forward ) => true;
}

public sealed class ChargerRush : InfectedCapture
{
	// z_charge_start_speed, z_charge_max_speed, z_charge_warmup and z_charge_duration.
	const float StartSpeed = 250, TopSpeed = 500, Warmup = 0.5f, MaxDuration = 2.5f;
	float _poundInterval = 1.5f, _firstPound = 0.6f;
	enum Phase { None, Charge, Pound, Stumble }
	[Sync( SyncFlags.FromHost )] Phase State { get; set; }
	readonly HashSet<GameObject> _hit = [];
	readonly HashSet<Prop> _props = [];
	string _rush, _pound, _stumble;
	protected override float Cooldown => 12;
	protected override void ResetAttack()
	{
		_hit.Clear();
		_props.Clear();
		State = Phase.None;
	}

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_rush = sequences.FindActivity( "ACT_TERROR_CHARGER_CHARGE" );
		_pound = sequences.FindActivity( "ACT_TERROR_CHARGER_PUMMEL" ) ?? sequences.FindActivity( "ACT_TERROR_CHARGER_POUND" );
		_poundInterval = Duration( _pound, 1.5f );
		_firstPound = _poundInterval * (sequences.Get( _pound )?.Events.FirstOrDefault( e => e.Name == "AE_CHARGER_POUND_SOUND" )?.Cycle ?? 0.4f);
		_stumble = sequences.FindActivity( "ACT_TERROR_SHOVED_BACKWARD" );
	}

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices => [(_rush, true), (_pound, true), (_stumble, false)];
	public override string Animation => State switch
	{
		Phase.Charge => _rush,
		Phase.Pound => _pound,
		Phase.Stumble => _stumble,
		_ => null
	};

	protected override float Opportunity( GameObject candidate, PlayerController[] survivors )
	{
		var delta = candidate.WorldPosition - WorldPosition;
		var line = delta.WithZ( 0 ).Normal;
		// Probe the approach only. A drop beyond the grab is still useful.
		var floor = WorldPosition;
		var approach = delta.WithZ( 0 ).Length - 40;
		for ( float along = 24; along < approach; along += 32 )
		{
			var step = FloorBelow( (WorldPosition + line * along).WithZ( floor.z ) );
			if ( !step.Hit || step.StartedSolid || step.Normal.z < 0.5f ) return -1;
			floor = step.EndPosition;
		}
		var count = 0;
		foreach ( var player in survivors )
		{
			if ( !CanTake( player.GameObject ) ) continue;
			var offset = player.WorldPosition - WorldPosition;
			var along = offset.Dot( line );
			if ( along < 0 || along > ChargeRange || (offset - line * along).Length > 40 ) continue;
			var wall = Sweep( WorldPosition, WorldPosition + line * along );
			if ( wall.Hit && wall.GameObject?.GetComponentInParent<Prop>()?.GetComponent<Rigidbody>() is not { MotionEnabled: true } )
			{
				if ( player.GameObject == candidate ) return -1;
				continue;
			}
			count++;
		}
		return count;
	}

	const float ChargeRange = TopSpeed * MaxDuration - (TopSpeed - StartSpeed) * Warmup * 0.5f;

	public override bool Think( GameObject target )
	{
		switch ( State )
		{
			case Phase.None:
				if ( !CanLaunch( target, ChargeRange ) ) return false;
				Npc.Movement?.Stop();
				Freeze();
				State = Phase.Charge;
				PlaySound( "ChargerZombie.Charge" );
				return true;
			case Phase.Charge:
				return Advance();
			case Phase.Stumble:
				if ( Started < 1.5f ) return true;
				State = Phase.None;
				return false;
			default:
				if ( !Holding || Victim.WorldPosition.Distance( WorldPosition ) > 120 )
				{
					Release();
					return false;
				}
				if ( NextDamage <= 0 )
				{
					NextDamage = _poundInterval;
					PlaySound( "ChargerZombie.Pummel" );
					Hurt( Victim.GameObject, 15 );
				}
				return true;
		}
	}

	static readonly BBox RushHull = new( new Vector3( -13, -13, 18 ), new Vector3( 13, 13, 72 ) );

	SceneTraceResult FloorBelow( Vector3 point ) =>
		Scene.Trace.Ray( point + Vector3.Up * 18, point + Vector3.Down * 40 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "player", "playercontroller", "npc", "ragdoll" ).Run();

	SceneTraceResult Sweep( Vector3 start, Vector3 end )
	{
		return Scene.Trace.Box( RushHull, start, end ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "player", "playercontroller", "ragdoll", "npc" ).Run();
	}

	// Sweep the whole step, including room ahead for the carried player. Never pull a victim through a wall.
	bool Advance()
	{
		if ( NpcConVars.NoTarget || _hit.Count > 0 && !Holding )
		{
			Release();
			return false;
		}
		var start = WorldPosition;
		var acceleration = System.Math.Clamp( Started / Warmup, 0, 1 );
		var speed = StartSpeed + (TopSpeed - StartSpeed) * acceleration;
		var step = Direction * (speed * Time.Delta);
		var ahead = Holding ? Direction * 38 : Vector3.Zero;
		var wall = Sweep( start, start + step + ahead );
		// Knock movable props aside once. A solid obstacle stops the rush.
		if ( wall.Hit && wall.GameObject.IsValid() && wall.GameObject.GetComponentInParent<Prop>() is { } prop &&
			prop.GetComponent<Rigidbody>() is { MotionEnabled: true } body && !prop.GetComponent<PlayerController>().IsValid() )
		{
			var contact = wall.HitPosition;
			wall = Scene.Trace.Box( RushHull, start, start + step + ahead ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( prop.GameObject ).WithoutTags( "trigger", "player", "playercontroller", "ragdoll" ).Run();
			if ( _props.Add( prop ) )
			{
				var impulse = (Direction + Vector3.Up * 0.25f).Normal * System.MathF.Min( 3000, speed * body.Mass );
				Npc.HitMeleeProp( prop.GameObject, contact, impulse, 20 );
			}
		}
		// z_charge_impact_angle: shallow contacts deflect the rush along
		// the surface. Sweep the redirected step before moving the victim.
		if ( wall.Hit && !wall.StartedSolid && wall.Normal.Dot( Direction ) is > -0.7f and < 0 )
		{
			var slide = (Direction - wall.Normal * wall.Normal.Dot( Direction )).WithZ( 0 ).Normal;
			if ( slide.LengthSquared > 0.9f )
			{
				Direction = slide;
				WorldRotation = Rotation.LookAt( Direction );
				step = Direction * (speed * Time.Delta);
				ahead = Holding ? Direction * 38 : Vector3.Zero;
				wall = Sweep( start, start + step + ahead );
			}
		}
		var end = wall.Hit ? start + Direction * System.MathF.Max( 0, wall.EndPosition.Distance( start ) - ahead.Length ) : start + step;
		var floor = FloorBelow( end );
		if ( floor.Hit && !floor.StartedSolid ) WorldPosition = floor.EndPosition;

		foreach ( var player in ((Charger)Npc).Survivors().OrderBy( p => p.WorldPosition.DistanceSquared( start ) ) )
		{
			var victim = player.GameObject;
			var along = (player.WorldPosition - start).Dot( Direction );
			if ( along < 0 || along > end.Distance( start ) + 40 || _hit.Contains( victim ) || !CanTake( victim ) ) continue;
			if ( player.WorldPosition.Distance( start + Direction * along ) > 40 || !Visible( victim ) ) continue;
			_hit.Add( victim );
			if ( !Holding && Take( victim, false ) ) PlaySound( "ChargerZombie.HitPerson" );
			else
			{
				// Bowl secondary contacts out of the lane, away from the centerline of the rush.
				var side = WorldRotation.Left;
				if ( (player.WorldPosition - start).Dot( side ) < 0 ) side = -side;
				var launch = (Direction + side + Vector3.Up).Normal;
				CreatureNpc.KnockbackPlayer( victim, launch * (550 + acceleration * 250) );
			}
			Hurt( victim, 10 );
		}
		if ( Holding ) Victim.Goal = WorldPosition + Direction * 38;
		if ( !wall.Hit && floor.Hit && Started < MaxDuration ) return true;
		if ( Holding )
		{
			State = Phase.Pound;
			NextDamage = _firstPound;
			PlaySound( "ChargerZombie.Smash" );
			return true;
		}
		Release();
		PlaySound( wall.Hit ? "ChargerZombie.HitWall" : "ChargerZombie.Miss" );
		if ( wall.Hit )
		{
			Started = 0;
			State = Phase.Stumble;
		}
		return true;
	}
}
