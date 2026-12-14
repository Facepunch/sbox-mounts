namespace Quake.Mods.Mg3;

public sealed partial class DancingGod
{
	[Property] public string EyePulse { get; set; }

	private void SpawnChasingEye()
	{
		if ( Eye is not { IsError: false } ) return;
		var position = WorldPosition + Vector3.Up * 300;
		var go = CreateEye( position, "Chasing eye" );
		go.AddComponent<ChasingEye>().Boss = this;
		if ( Networking.IsActive ) go.NetworkSpawn();
		ShowEyeArrival( position );
	}
}

[Hide]
public sealed class ChasingEye : Component, Component.IDamageable
{
	internal DancingGod Boss { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 300;
	public float MaxHealth => 300;
	private TimeUntil steer = 0.1f;
	private Vector3 velocity;
	private bool pulse = true;
	private static readonly BBox Hull = new( new Vector3( -32, -32, -24 ), new Vector3( 32, 32, 64 ) );

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Boss.IsValid() || Boss.Health <= 0 ) { GameObject.Destroy(); return; }
		if ( steer <= 0 && Boss.Target.IsValid() )
		{
			var target = Boss.Target.WorldPosition + Vector3.Up * 24;
			float speed = velocity.Length;
			if ( speed < 300 ) speed += 10;
			var direction = (target - WorldPosition).Normal * 0.3f + velocity.Normal * 0.7f;
			if ( WorldPosition.z < target.z + 32 ) direction = direction.WithZ( 0 ).Normal;
			if ( !direction.IsNearlyZero() ) WorldRotation = Rotation.LookAt( direction );
			velocity = direction * speed;
			if ( pulse && Boss.EyePulse is not null ) MapAudio.Play( Boss.EyePulse, WorldPosition );
			pulse = !pulse;
			steer = 0.1f;
		}

		if ( velocity.IsNearlyZero() ) return;
		var hit = Scene.Trace.Box( Hull, WorldPosition, WorldPosition + velocity * Time.Delta )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( Boss.GameObject ).WithoutTags( "trigger" ).Run();
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit && !hit.StartedSolid ) return;
		if ( hit.GameObject?.GetComponentInParent<IDamageable>() is { Health: > 0 } targetActor )
			targetActor.OnDamage( new DamageInfo( 500, Boss.GameObject, GameObject ) { Origin = WorldPosition, Position = hit.HitPosition } );
		velocity -= hit.Normal * System.MathF.Min( 0, Vector3.Dot( velocity, hit.Normal ) );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Health <= 0 || hit.Damage <= 0 ) return;
		float damage = DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		Health -= damage;
		if ( Health <= 0 )
		{
			if ( Boss.IsValid() ) PaletteBurst.Show( WorldPosition, Boss.EyeDeathColors );
			GameObject.Destroy();
		}
		else if ( hit.Attacker.IsValid() )
		{
			var away = (WorldPosition - hit.Attacker.WorldPosition).WithZ( 0 ).Normal;
			velocity += (away * 0.8f + Vector3.Up * 0.2f) * (10 * damage);
		}
	}
}
