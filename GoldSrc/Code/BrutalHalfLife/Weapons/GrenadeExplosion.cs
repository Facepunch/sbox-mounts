using GoldSrc.HalfLife;
using SparkShower = GoldSrc.HalfLife.SparkShower;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class GrenadeExplosion : Component
{
	SpriteRenderer _wave;
	Vector2 _frameSize;
	float _scale, _growth, _opacity, _fade;
	bool _onSurface;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Show( Vector3 origin, bool hit, Vector3 contact, Vector3 normal, bool underwater )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "bhl" ) is not GameMount mount ) return;

		// The Fire01 message chooses the fire animation and then one of three size and height pairs.
		var tall = Game.Random.Int( 0, 1 ) == 1;
		var variant = Game.Random.Int( 0, 2 );
		var scale = (tall ? 0.6f : 0.8f) - 0.2f * variant;
		var height = (tall ? 5 : 10) - 10 * variant;
		var fire = Blast.SpriteEffect( "Brutal grenade fireball", tall ? "fire03" : "fire01",
			origin + Vector3.Up * height, scale, tall ? 35 : 30, mount: mount );
		if ( fire.IsValid() )
		{
			var renderer = fire.GetComponent<SpriteRenderer>();
			renderer.Color = new Color32( 255, 255, 255, 180 );
			renderer.Billboard = SpriteRenderer.BillboardMode.YOnly;
			GrenadeExplosionLight.Show( origin );
		}

		var glow = Blast.SpriteEffect( "Brutal grenade glow", "animglow01", origin + Vector3.Down * 10, 1, 36, mount: mount );
		if ( glow.IsValid() ) glow.GetComponent<SpriteRenderer>().Color = new Color32( 200, 200, 200, 150 );
		Wave( mount, origin, "wave", Game.Random.Float( 0.07f, 0.1f ), Game.Random.Int( 65, 90 ) * 0.7f,
			new Color32( 216, 216, 175, (byte)Game.Random.Int( 140, 186 ) ), Game.Random.Int( 900, 1000 ) * 0.9f );

		if ( hit )
		{
			ImpactDecal.Place( contact, normal, $"scorch{Game.Random.Int( 1, 3 )}", 48, mount );
			var pale = Game.Random.Int( 0, 100 ) < 30;
			var color = pale ? new Color32( 255, 255, 192, 156 ) : new Color32( 255, 255, 255, 255 );
			Wave( mount, contact + Vector3.Up * 2, "wave_ground", Game.Random.Float( 2, 2.4f ), Game.Random.Int( 65, 90 ) * 0.25f,
				color, Game.Random.Int( 600, 800 ) * 1.26f, normal );
		}

		if ( underwater )
			Blast.Bubbles( origin, 40, Game.Random.Int( 140, 200 ), "Brutal grenade bubbles", mount );
		else
		{
			var showers = Game.Random.Int( 0, 2 );
			for ( var i = 0; i < showers; ++i ) SparkShower.Spawn( origin, normal, mount );
		}
	}

	static void Wave( GameMount mount, Vector3 position, string asset, float scale, float growth, Color color, float fade, Vector3? normal = null )
	{
		var go = Blast.SpriteEffect( "Brutal grenade " + asset, asset, position, scale, 10, mount: mount );
		if ( !go.IsValid() ) return;
		var effect = go.AddComponent<GrenadeExplosion>();
		effect._wave = go.GetComponent<SpriteRenderer>();
		effect._wave.Color = color;
		effect._frameSize = effect._wave.Size / scale;
		effect._scale = scale;
		effect._growth = growth;
		effect._opacity = color.a;
		effect._fade = fade / 255f;
		go.GetComponent<TemporaryEffect>().DestroyAfterSeconds = color.a / effect._fade;
		if ( normal is { } surface )
		{
			effect._onSurface = true;
			effect._wave.Billboard = SpriteRenderer.BillboardMode.None;
			go.WorldRotation = Rotation.LookAt( surface );
		}
	}

	protected override void OnUpdate()
	{
		_scale += _growth * Time.Delta;
		_opacity = System.MathF.Max( 0, _opacity - _fade * Time.Delta );
		_wave.Size = _frameSize * _scale;
		_wave.Color = _wave.Color.WithAlpha( _opacity );
		if ( _onSurface ) WorldRotation *= Rotation.FromAxis( Vector3.Forward, 200 * Time.Delta );
	}
}

[Hide]
public sealed class GrenadeExplosionLight : Component
{
	PointLight _light;
	TimeSince _age;

	internal static void Show( Vector3 origin )
	{
		var go = new GameObject( false, "Brutal grenade light" ) { NetworkMode = NetworkMode.Never, WorldPosition = origin };
		var effect = go.AddComponent<GrenadeExplosionLight>();
		effect._light = go.AddComponent<PointLight>();
		effect._light.LightColor = new Color32( 198, 78, 0, 255 );
		effect._light.Radius = 150;
		effect._light.Shadows = false;
		effect._age = 0;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 20;
		go.Enabled = true;
	}

	protected override void OnUpdate() => _light.Radius = 150 - _age;
}
