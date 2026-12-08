using GoldSrc.HalfLife;
using GoldSrc.Maps;
using Sandbox.Npcs;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class HookedHead : NpcProjectile, Component.IDamageable
{
	const string FlightTag = "cof_hooked_head";
	const float CruiseSpeed = 500;
	const float GuideInterval = 0.1f;
	const float SightRange = 512;
	const float ViewDot = 0.9f;
	static readonly BBox Hull = new( Vector3.Zero, new Vector3( 33, 41, 13 ) );

	float _health = 1;
	Vector3 _lastKnown;
	TimeUntil _nextGuide;
	internal override float LaunchSpeed => 300;
	internal override float Lifetime => 5.1f;
	internal override string HitTag => "bullet";

	internal override void PrepareLaunch()
	{
		GameObject.Tags.Add( FlightTag );
		var box = GameObject.AddComponent<BoxCollider>();
		box.Center = Hull.Center;
		box.Scale = Hull.Size;
		_nextGuide = 0.2f;
		_lastKnown = WorldPosition + WorldRotation.Forward * SightRange;
	}

	internal override void Guide()
	{
		if ( _nextGuide > 0 ) return;
		_nextGuide = GuideInterval;
		if ( !BaseNpc.IsLiveTarget( Target ) )
			Target = Scene.GetAllComponents<PlayerController>().Select( player => player.GameObject ).Where( CanAcquire )
				.MinBy( target => target.WorldPosition.DistanceSquared( WorldPosition ) );

		if ( Target.IsValid() && CanSee( Target ) ) _lastKnown = Npc.TargetBodyPosition( Target );
		else _lastKnown += Velocity * (CruiseSpeed * GuideInterval);
		var aim = (_lastKnown - WorldPosition).Normal;
		var current = Velocity.Length < 0.1f ? aim : Velocity.Normal;
		var heading = (aim + current).Normal;
		if ( Shooter.IsValid() )
			heading += new Vector3( Game.Random.Float( -0.1f, 0.1f ), Game.Random.Float( -0.1f, 0.1f ), Game.Random.Float( -0.1f, 0.1f ) );
		Velocity = heading * CruiseSpeed;
		if ( !Velocity.IsNearlyZero() ) WorldRotation = Rotation.LookAt( Velocity );
	}

	bool CanAcquire( GameObject candidate )
	{
		var offset = candidate.WorldPosition - WorldPosition;
		return BaseNpc.IsLiveTarget( candidate ) && offset.LengthSquared <= SightRange * SightRange &&
			WorldRotation.Forward.Dot( offset.WithZ( 0 ).Normal ) >= ViewDot && CanSee( candidate );
	}

	bool CanSee( GameObject target )
	{
		var trace = Scene.Trace.Ray( WorldPosition, Npc.TargetEyePosition( target ) ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( FlightTag, "npc", "player", "playercontroller", "trigger" ).Run();
		return !trace.Hit || trace.GameObject?.Root == target.Root;
	}

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) =>
		Scene.Trace.Box( Hull, start, end ).WithoutTags( FlightTag, "trigger" );

	internal override void OnImpact( IDamageable victim, Vector3 position, Vector3 normal )
	{
		if ( victim is Component component && component.GetComponentInParent<PlayerController>() is { } player )
			DamageVictim( MapState.PlayerVitals( player ), position );
		Splatter( position, "roofboss/rb_headhit.wav", 1 );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _health <= 0 || damage.Damage <= 0 ) return;
		_health -= damage.Damage;
		if ( _health > 0 ) return;
		Splatter( WorldPosition, "roofboss/rb_headdeath.wav", Game.Random.Int( 90, 110 ) / 100f );
		GameObject.Destroy();
	}

	void Splatter( Vector3 position, string sample, float pitch )
	{
		ModelMount?.NpcAudio.Emit( sample, position, pitch: pitch, attenuation: 0.8f );
		BloodEffects.Spray( Npc.BloodColor.Red, position, 5, "cof" );
	}
}
