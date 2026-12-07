namespace GoldSrc.HalfLife;

public partial class Npc
{
	internal sealed record SavedMagazine( int Rounds, float ShotDelay );

	internal virtual SavedMagazine CaptureMagazine() => null;
	internal virtual void RestoreMagazine( SavedMagazine magazine ) { }

	// GoldSrc shares tracer cadence across NPCs firing in the same game.
	static uint _tracerCount;

	internal void PlayGunshot( string sample, Vector3 origin, float volume = 1, float pitch = 1, float attenuation = GoldSrcSoundEvents.Normal )
	{
		EmitSound( sample, origin, volume, pitch, attenuation: attenuation );
		EmitStimulus( Sandbox.Npcs.StimulusKinds.Gunshot, radius: 384, lifetime: 0.3f );
	}

	internal void TraceBullets( Vector3 origin, Vector3 end, int count, float amount, float spread, float range, int tracerFrequency = 4 )
		=> TraceBullets( GameObject, origin, end, count, amount, spread, range, tracerFrequency );

	internal static void TraceBullets( GameObject source, Vector3 origin, Vector3 end, int count, float amount, float spread, float range, int tracerFrequency, GameObject attacker = null )
	{
		var aim = Rotation.LookAt( end - origin );
		for ( int i = 0; i < count; ++i )
			TraceBullet( source, origin, SpreadDirection( aim, spread ), amount, range, tracerFrequency, attacker );
	}

	internal static Vector3 SpreadDirection( Rotation aim, float spread )
	{
		float x, y;
		do
		{
			x = Game.Random.Float( -0.5f, 0.5f ) + Game.Random.Float( -0.5f, 0.5f );
			y = Game.Random.Float( -0.5f, 0.5f ) + Game.Random.Float( -0.5f, 0.5f );
		} while ( x * x + y * y > 1 );
		return aim.Forward + spread * (aim.Right * x + aim.Up * y);
	}

	internal void TraceBullet( Vector3 origin, Vector3 direction, float amount, float range, int tracerFrequency )
		=> TraceBullet( GameObject, origin, direction, amount, range, tracerFrequency );

	static void TraceBullet( GameObject source, Vector3 origin, Vector3 direction, float amount, float range, int tracerFrequency, GameObject attacker = null )
	{
		var trace = source.Scene.Trace.Ray( origin, origin + direction * range ).IgnoreGameObjectHierarchy( source )
			.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller" ).UseHitboxes().Run();
		if ( tracerFrequency > 0 && _tracerCount++ % tracerFrequency == 0 )
			BulletEffects.Tracer( origin, trace.EndPosition );
		if ( !trace.Hit ) return;

		var victim = trace.GameObject?.GetComponentInParent<Component.IDamageable>();
		var flesh = trace.GameObject.IsValid() && ClassOf( trace.GameObject ) is not (MonsterClass.None or MonsterClass.Machine);
		BulletEffects.Impact( trace, flesh, victim is null );
		if ( victim is null ) return;
		var damage = new DamageInfo { Damage = amount, Hitbox = trace.Hitbox, Origin = origin, Position = trace.EndPosition, Attacker = attacker ?? source, Weapon = source };
		damage.Tags.Add( "bullet" );
		damage.Tags.Add( "nevergib" );
		victim.OnDamage( damage );
	}
}
