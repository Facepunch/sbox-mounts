using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class StreakSpiral : MapEntity
{
	[Property] public float Height { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float Elapsed { get; set; }

	// GoldSrc tracer colors 8 through 11.
	static readonly Color32[] Colors = [new( 255, 130, 90 ), new( 255, 140, 90 ), new( 200, 130, 90 ), new( 255, 120, 70 )];
	ParticleEffect _sparks;
	TimeUntil _next;

	protected override void OnStart()
	{
		if ( Duration <= 0 ) { Kill(); return; }
		if ( !Application.IsDedicatedServer && Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount )
			_sparks = StreakSplash.Create( GameObject, mount );
		_next = 0.1f;
	}

	protected override void OnUpdate()
	{
		while ( _next <= 0 && Elapsed < Duration )
		{
			var fraction = Elapsed / Duration;
			var radial = Rotation.FromYaw( fraction * 360 * 8 ).Forward;
			var point = WorldPosition + (radial * Radius + Vector3.Up * Height) * fraction;
			if ( _sparks.IsValid() )
				StreakSplash.Emit( _sparks, point, Vector3.Up * Game.Random.Float( 50, 150 ), Colors[Game.Random.Int( 0, 3 )], 20 );
			Elapsed += 0.1f;
			_next += 0.1f;
		}
		if ( Elapsed < Duration ) return;
		GameObject.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.5f;
		Enabled = false;
	}
}
