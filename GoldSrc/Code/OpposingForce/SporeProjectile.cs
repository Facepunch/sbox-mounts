using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Hide]
public sealed class SporeProjectile : NpcProjectile
{
	private const float SporeDamage = 50;
	private const string SporeModel = "mount://opfor/gearbox/models/spore.mdl.vmdl";
	private TimeUntil _bounceSound, _trailAt;
	private ParticleEffect _trail;
	private bool _settled;
	[Property] public bool Lobbed { get; set; }
	[Property] public bool FromPlant { get; set; }

	[Property] public bool FromNpc { get; set; }

	internal int Bounces { get; private set; }

	internal static void ThrowFromNpc( GameObject shooter, Vector3 origin, Vector3 velocity ) =>
		Fire<SporeProjectile>( shooter, SporeModel, SporeDamage, null, origin, velocity.Normal, velocity.Length, spore =>
		{
			spore.Lobbed = true;
			spore.FromNpc = true;
		} );

	internal static SporeProjectile Launch( GameObject shooter, Vector3 origin, Vector3 direction, bool lob, bool fromPlant = false )
		=> Fire<SporeProjectile>( shooter, SporeModel, SporeDamage, null, origin, direction, lob ? 800 : 1200, spore =>
		{
			spore.Lobbed = lob;
			spore.FromPlant = fromPlant;
		} );

	internal override string HitTag => "generic";
	internal override float Lifetime => 15;

	internal override void Guide()
	{
		if ( Lobbed && Age >= (FromPlant || FromNpc ? 4 : 2) )
		{
			Explode( WorldPosition, Vector3.Zero );
			return;
		}
		if ( Lobbed && !_settled ) Velocity += Scene.PhysicsWorld.Gravity * (FromPlant || FromNpc ? 0.5f : 1) * Time.Delta;
		if ( !Velocity.IsNearlyZero() ) WorldRotation = Rotation.LookAt( Velocity );
	}

	internal override void HandleContact( SceneTraceResult hit )
	{
		var victim = hit.GameObject?.GetComponentInParent<IDamageable>();
		if ( Lobbed && victim is null )
		{
			Bounces++;
			var speed = Velocity.Dot( hit.Normal );
			Velocity -= hit.Normal * (1.5f * speed);
			WorldPosition = hit.EndPosition + hit.Normal * 0.1f;
			if ( hit.Normal.z > 0.7f && Velocity.Length < 60 )
			{
				_settled = true;
				Velocity = Vector3.Zero;
			}
			else if ( _bounceSound <= 0 )
			{
				_bounceSound = 0.15f;
				ModelMount?.NpcAudio.Emit( "weapons/splauncher_bounce.wav", hit.EndPosition, 0.25f );
			}
			return;
		}

		DamageVictim( victim, hit.EndPosition, hit.Hitbox );
		Explode( hit.EndPosition, hit.Normal );
	}

	private void Explode( Vector3 position, Vector3 normal )
	{
		Blast.DamageInRadius( GameObject, Shooter, position + normal, Damage, 200, "blast", "alwaysgib" );
		ModelMount?.NpcAudio.Emit( "weapons/splauncher_impact.wav", position );
		ShowImpact( position, normal );
		GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || _trailAt > 0 ) return;
		_trailAt = 0.03f;
		if ( !_trail.IsValid() )
		{
			if ( ModelMount?.GetIndexedSprite( "tinyspit" ) is not { } sprite ) return;
			var visuals = new GameObject( GameObject, true, "Spore trail" ) { NetworkMode = NetworkMode.Never };
			_trail = visuals.AddComponent<ParticleEffect>();
			_trail.ApplyShape = true;
			_trail.InitialScale = 3;
			_trail.Lifetime = 0.35f;
			visuals.AddComponent<ParticleSpriteRenderer>().Sprite = sprite;
		}

		for ( int i = 0; i < 2; i++ )
		{
			if ( _trail.Emit( WorldPosition, 0 ) is not { } particle ) continue;
			particle.Velocity = -WorldRotation.Forward * 40 + Vector3.Random * 16;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void ShowImpact( Vector3 position, Vector3 normal )
	{
		if ( Sandbox.Mounting.Directory.Get( "opfor" ) is not GameMount mount ) return;
		var origin = position + normal * 8;
		Blast.SpriteEffect( mount, "Spore burst", "spore_exp_01", origin, 0.5f, 20 );
		Blast.SpriteEffect( mount, "Spore flash", "spore_exp_c_01", origin, 0.4f, 20 );
	}
}
