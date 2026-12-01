using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Carcass" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_roofboss", "carcassboss", MonsterClass.AlienMonster, 1000, 12, 72, 140,
	Mount = "cof", Movement = NpcMovement.Stationary, Attack = NpcAttack.Projectile, ProjectileModel = "hookedhead",
	Damage = 6, Blood = Npc.BloodColor.Red )]
public sealed class Carcass : Npc
{
	const float ThinkInterval = 0.1f;
	const float VolleyDuration = 10;
	const float HeadInterval = 1;
	const float WaypointReach = 80;
	const float WaypointRange = 4096;
	const float TurnSpeed = 90;

	[Property, Hide] public Vector3[] Waypoints { get; set; } = [];

	TimeUntil _nextThink, _mouthCloses, _nextHead, _nextVoice, _nextAttackVoice, _nextDecision, _roamEnds;
	Vector3? _destination;
	bool _lastDecisionWasVolley;

	internal override float ViewDot => -0.7f;
	internal override string[] ExtraActions => ["attack"];
	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = -2;
	internal override void ApplyMapProperties( Bsp.Entity entity ) => Health = Definition.Health;
	internal override StudioSequence SelectFlinch( Component.IDamageable.DamageEvent hit ) => null;
	internal override void ShowWound( Component.IDamageable.DamageEvent hit ) =>
		BloodEffects.Wound( GameObject, Definition.Blood, hit.DamageInfo, hit.AcceptedDamage, "cof" );

	protected override GameObject CreateCorpse() => null;

	protected override void Think()
	{
		if ( Find( "attack" ) is not { } attack || _nextThink > 0 ) return;
		_nextThink = ThinkInterval;
		PlayAmbientVoice();
		var target = VisiblePlayer();
		if ( Action == "attack" )
		{
			if ( target.IsValid() ) Face( target.WorldPosition );
			UpdateVolley( target );
			return;
		}
		if ( AdvanceAction() ) return;
		if ( MoveToWaypoint() || _nextDecision > 0 )
		{
			if ( !_destination.HasValue && target.IsValid() ) Face( target.WorldPosition );
			return;
		}

		var point = SelectWaypoint();
		if ( target.IsValid() && (!point.HasValue || Game.Random.Int( 0, _lastDecisionWasVolley ? 7 : 2 ) == 1) )
		{
			Face( target.WorldPosition );
			BeginVolley( attack );
			UpdateVolley( target );
		}
		else if ( point.HasValue )
		{
			_destination = point;
			_roamEnds = 10;
			_lastDecisionWasVolley = false;
		}
	}

	GameObject VisiblePlayer() => Scene.GetAllComponents<PlayerController>().Select( player => player.GameObject )
		.Where( target => IsLiveTarget( target ) && InViewCone( target.WorldPosition - WorldPosition ) &&
			CanSeeTargetEyes( target, submerged: false ) )
		.MinBy( target => WorldPosition.DistanceSquared( target.WorldPosition ) );

	Vector3? SelectWaypoint()
	{
		var available = Waypoints.Skip( 1 ).Where( point =>
			point.DistanceSquared( WorldPosition ) <= WaypointRange * WaypointRange ).ToArray();
		return available.Length == 0 ? null : available[Game.Random.Int( 0, available.Length - 1 )];
	}

	bool MoveToWaypoint()
	{
		if ( _destination is not { } point ) return false;
		var offset = point - WorldPosition;
		if ( _roamEnds <= 0 || offset.LengthSquared <= WaypointReach * WaypointReach )
		{
			if ( _roamEnds > 0 ) _nextDecision = Game.Random.Int( 2, 7 );
			_destination = null;
			return false;
		}

		var radius = Definition.Radius;
		var hull = new BBox( new Vector3( -radius, -radius, 0 ), new Vector3( radius, radius, Definition.Height ) );
		var end = WorldPosition + offset.Normal * (Definition.Speed * ThinkInterval);
		var trace = Scene.Trace.Box( hull, WorldPosition, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !trace.StartedSolid ) WorldPosition = trace.EndPosition;
		Face( point );
		return true;
	}

	void Face( Vector3 position )
	{
		var direction = (position - WorldPosition).WithZ( 0 );
		if ( direction.IsNearlyZero() ) return;
		var facing = Rotation.LookAt( direction );
		var angle = WorldRotation.Distance( facing );
		WorldRotation = angle <= TurnSpeed * ThinkInterval ? facing
			: Rotation.Slerp( WorldRotation, facing, TurnSpeed * ThinkInterval / angle );
	}

	void BeginVolley( StudioSequence attack )
	{
		_lastDecisionWasVolley = true;
		_mouthCloses = VolleyDuration;
		_nextHead = 0;
		PlayAction( attack );
		EmitSound( "roofboss/rb_stomopen.wav", WorldPosition, pitch: Game.Random.Int( 90, 110 ) / 100f, attenuation: 0 );
	}

	void UpdateVolley( GameObject target )
	{
		if ( _mouthCloses <= 0 )
		{
			InterruptAction();
			EmitSound( "roofboss/rb_stomclose.wav", WorldPosition, pitch: Game.Random.Int( 90, 110 ) / 100f, attenuation: 0 );
			return;
		}
		if ( _nextHead > 0 ) return;
		_nextHead = HeadInterval;
		if ( _nextAttackVoice <= 0 && Game.Random.Int( 0, 1 ) == 1 )
		{
			var sample = Game.Random.Int( 1, 2 );
			EmitSound( $"roofboss/rb_attack{sample}.wav", WorldPosition, attenuation: 0 );
			_nextAttackVoice = sample == 1 ? 1.66f : 2.93f;
		}

		var attachment = Renderer.GetAttachment( "attachment1" ) ?? WorldTransform;
		NpcProjectile.Fire<HookedHead>( GameObject, ProjectilePath, Definition.Damage, target,
			attachment.Position, attachment.Rotation.Forward, null );
	}

	void PlayAmbientVoice()
	{
		if ( _nextVoice > 0 ) return;
		var sample = Game.Random.Int( 1, 2 );
		EmitSound( $"roofboss/rb_mouthidle{sample}.wav", WorldPosition, attenuation: 0 );
		_nextVoice = sample == 1 ? 7.49f : 9.43f;
	}

	internal override void PainSound() =>
		EmitSound( $"roofboss/rb_hurt{Game.Random.Int( 1, 3 )}.wav", WorldPosition, attenuation: 0 );

	internal override void DeathSound() => EmitSound( "roofboss/rb_death.wav", WorldPosition, attenuation: 0 );
}
