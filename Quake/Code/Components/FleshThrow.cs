namespace Quake;

public sealed class FleshThrow : MonsterAttack
{
	[Property] public Model Chunk { get; set; }
	[Property] public string ThrowSound { get; set; }
	[Property] public string HitSound { get; set; }
	[Property] public string MissSound { get; set; }

	internal string ImmuneTag { get; set; }

	internal void Release( GameObject owner, GameObject enemy, int variant, float damage )
	{
		if ( !Networking.IsHost || Chunk is not { IsError: false } ) return;
		var offset = variant switch { 0 => new Vector3( -10, -22, 30 ), 1 => new Vector3( -10, -24, 29 ), _ => new Vector3( -12, -19, 29 ) };
		var rotation = owner.WorldRotation;
		var origin = owner.WorldPosition + rotation.Forward * offset.x + rotation.Right * offset.y + Vector3.Up * offset.z;
		var go = new GameObject( false, "Flesh" ) { WorldPosition = origin };
		go.Tags.Add( "projectile" );
		go.AddComponent<TrailModelRenderer>().Model = Chunk;
		var impact = go.AddComponent<FleshImpact>();
		impact.Velocity = ((enemy.WorldPosition + Vector3.Up * 24 - origin).Normal * 600).WithZ( 200 );
		impact.Thrower = owner;
		impact.Damage = damage;
		impact.ImmuneTag = ImmuneTag;
		impact.HitSound = HitSound;
		impact.MissSound = MissSound;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 2.5f;
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
		if ( ThrowSound is not null ) MapAudio.Play( ThrowSound, owner.WorldPosition );
	}
}

[Hide]
public sealed class FleshImpact : Component
{
	internal GameObject Thrower;
	internal float Damage;
	internal string ImmuneTag;
	internal string HitSound, MissSound;
	internal Vector3 Velocity;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		var step = (Velocity + Vector3.Down * (400 * Time.Delta)) * Time.Delta;
		Velocity += Vector3.Down * (800 * Time.Delta);
		WorldRotation *= Rotation.From( 3000 * Time.Delta, 1000 * Time.Delta, 2000 * Time.Delta );
		var hit = ProjectileTrace.Move( this, step.Normal, step.Length, Thrower );
		if ( !hit.Hit && !hit.StartedSolid ) return;
		if ( hit.GameObject?.GetComponentInParent<IDamageable>() is { } target )
		{
			if ( ImmuneTag is not null && target is Component actor && actor.GameObject.Tags.Has( ImmuneTag ) )
			{
				GameObject.Destroy();
				return;
			}
			target.OnDamage( new DamageInfo( Damage, Thrower.IsValid() ? Thrower : GameObject, GameObject )
				{ Origin = WorldPosition, Position = WorldPosition } );
			if ( HitSound is not null ) MapAudio.Play( HitSound, WorldPosition );
			GameObject.Destroy();
		}
		else
		{
			if ( MissSound is not null ) MapAudio.Play( MissSound, WorldPosition );
			Enabled = false;
		}
	}
}
