namespace IdTech3.jedi;

internal static class JediWeaponEffects
{

	public static void Line( Scene scene, Vector3 start, Vector3 end, Color color, float width = 1, float lifetime = .1f, string shader = null )
	{
		if ( Application.IsDedicatedServer )
			return;
		using var scope = scene.Push();
		var go = new GameObject( true, "Jedi weapon effect" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var line = go.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.Face = SceneLineObject.FaceMode.Camera;
		line.Opaque = false;
		line.VectorPoints = [start, end];
		line.Color = color;
		line.Width = .2f;
		if ( shader != null && Sandbox.Mounting.Directory.Get( "jediacademy" ) is JediAcademyMount mount )
			line.Texturing = line.Texturing with
			{
				Material = mount.NativeLineMaterial( shader ),
				WorldSpace = false
			};
		var fade = go.AddComponent<JediBeamFade>();
		fade.Line = line;
		fade.Color = color;
		fade.Width = width;
		fade.Lifetime = lifetime;
		line.Additive = true;
		line.Lighting = false;
		line.CastShadows = false;
		go.AddComponent<JediWeaponEffectLifetime>().Lifetime = lifetime;
	}

	internal static void SaberClash( Scene scene, Vector3 position )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "jediacademy" ) is not JediAcademyMount mount )
			return;
		var sprite = mount.NativeEffectSprite( "gfx/effects/saberflare" );
		if ( sprite == null ) return;

		using var scope = scene.Push();
		var go = new GameObject( true, "Saber clash flare" ) { WorldPosition = position };
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var renderer = go.AddComponent<SpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Billboard = SpriteRenderer.BillboardMode.Always;
		renderer.Size = new Vector2( 24 );
		renderer.Lighting = false;
		renderer.Shadows = false;
		renderer.Opaque = false;
		renderer.Additive = true;
		go.AddComponent<JediSaberClashFade>().Sprite = renderer;
	}

	public static void Impact( Scene scene, Vector3 position, JediWeaponId id, float radius, Vector3 normal = default, bool secondary = false, bool flesh = false )
	{
		JediEffectPlayer.Play( scene, JediWeaponPresentation.Impact( id, secondary, flesh ), position, normal.Length > .1f ? normal : Vector3.Up );
		if ( id == JediWeaponId.Thermal )
			JediEffectPlayer.Play( scene, "thermal/shockwave", position, Vector3.Up );
	}

	public static SoundHandle Sound( string path, Vector3 position, bool loop = false ) =>
		Sound( Sandbox.Mounting.Directory.Get( "jediacademy" ) as JediMount, path, position, loop );

	internal static SoundHandle Sound( JediMount mount, string path, Vector3 position, bool loop = false )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) || mount == null )
			return null;
		var file = mount.LoadWeaponSample( path, loop );
		if ( file == null || file.IsError )
			return null;
		var handle = Sandbox.Sound.PlayFile( file );
		if ( handle != null )
		{
			handle.Position = position;
			handle.Volume = .8f;
			handle.ListenLocal = false;
			handle.SpacialBlend = 1;
			handle.Distance = 1500;
			handle.MinDistance = 64;
			handle.DistanceAttenuation = true;
		}
		return handle;
	}
}

[Hide]
public sealed class JediWeaponEffectLifetime : Component
{
	public float Lifetime { get; set; } = .1f;
	private TimeSince age;
	protected override void OnEnabled() => age = 0;
	protected override void OnUpdate()
	{
		if ( age >= Lifetime )
			GameObject.Destroy();
	}
}

[Hide]
public sealed class JediSaberClashFade : Component
{
	internal SpriteRenderer Sprite { get; set; }
	private TimeSince age;
	protected override void OnEnabled() => age = 0;
	protected override void OnUpdate()
	{
		const float lifetime = .15f;
		if ( !Sprite.IsValid() || age >= lifetime )
		{
			GameObject.Destroy();
			return;
		}

		Sprite.Color = Color.White.WithAlpha( 1 - age / lifetime );
	}
}
