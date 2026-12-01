using GoldSrc.HalfLife;

namespace GoldSrc.CrackLifeAnniversary;

[Title( "Built Sentry" ), Category( "Crack-Life: Anniversary" )]
[NpcDefinition( "monster_builtsentry", "sentry", MonsterClass.PlayerAlly, 40, 16, 64, 0,
	Attack = NpcAttack.Bullet, Damage = 4, Range = 1200, Movement = NpcMovement.Stationary,
	AttackSequence = "fire", IdleSequence = "idle_off", Mount = "clanniversary" )]
public sealed class BuiltSentry : AutomatedTurret
{
	internal override float SearchDuration => float.PositiveInfinity;
	internal override float MinimumElevation => -60;
	internal override float RetractedHeight => 32;
	internal override float DeployedHeight => 32;
	internal override Vector3 TurretHullCenter( float halfHeight ) => Vector3.Up * halfHeight;
	internal override float GunHeight => 48;
	internal override bool CanBerserk => false;
	internal override float RetractedDamageScale => 1;
	internal override string ShotSound => "turret/tu_fire1.wav";

	internal static readonly BBox PlacementHull = new( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 64 ) );
	Vector3 _tossVelocity;
	bool _tossing;

	internal void Toss( Vector3 launchVelocity )
	{
		_tossVelocity = launchVelocity;
		_tossing = true;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !_tossing || Health <= 0 ) return;

		var gravityStep = Scene.PhysicsWorld.Gravity * Time.Delta;
		var start = WorldPosition;
		var end = start + (_tossVelocity + gravityStep * 0.5f) * Time.Delta;
		_tossVelocity += gravityStep;
		var hit = Scene.Trace.Box( PlacementHull, start, end ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger" ).Run();
		if ( !hit.StartedSolid ) WorldPosition = hit.EndPosition;
		if ( !hit.Hit && !hit.StartedSolid ) return;

		if ( hit.StartedSolid || hit.Normal.z >= 0.7f )
		{
			_tossing = false;
			_tossVelocity = Vector3.Zero;
			return;
		}

		WorldPosition += hit.Normal * 0.1f;
		_tossVelocity -= hit.Normal * System.MathF.Min( _tossVelocity.Dot( hit.Normal ), 0 );
	}

	protected override void Think()
	{
		if ( !_tossing ) base.Think();
	}
}
