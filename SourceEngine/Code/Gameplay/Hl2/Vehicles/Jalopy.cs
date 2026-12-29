namespace Source1.Hl2;

/// <summary>Episode Two's unarmed jeep, driven by scripts/vehicles/jalopy.txt in GMod.</summary>
public sealed class Jalopy : Jeep
{
	internal static void Build( EntityPrefab prefab ) =>
		CreateJeep<Jalopy>( prefab, "Drive Jalopy", new( -27, 17.5f, 8 ), new( -31.31f, 17.74f, 57.97f ) );

	protected override Vector3 EnginePosition => new( 64.5f, -0.85f, 40 );
	protected override (float Force, float MaxMph) Boost => (1.1f, 42);
	protected override string SoundPrefix => "JNK_";
	protected override Wheel[] Wheels => Axles;

	static readonly Wheel[] Axles =
	[
		new( 41.97f, 40.45f, 16.65f, 9, 16.29f, 10.29f ),
		new( 41.28f, -42.45f, 16.65f, 9, 17.28f, 11.28f ),
		new( -87.44f, 39.85f, 19.8f, 15, 19.33f, 15.59f ),
		new( -88.11f, -38.61f, 19.8f, 15, 20, 16 )
	];

	static readonly string[] Lights = ["rearlight_r", "rearlight_l", "headlight_r", "headlight_l"];
	readonly MapSprite[] _hazards = new MapSprite[Lights.Length];

	// Only leaving the seat starts the hazards. A stalled engine with a driver doesn't count.
	[Sync( SyncFlags.FromHost )] float HazardStart { get; set; }

	protected override void OnDriverChanged( PlayerController driver ) =>
		HazardStart = driver.IsValid() ? 0 : Time.Now + 0.1f;

	protected override void Animate()
	{
		base.Animate();
		if ( Application.IsDedicatedServer ) return;

		var elapsed = Time.Now - HazardStart;
		var blink = HazardStart > 0 && elapsed >= 0 && elapsed % 0.75f < 0.5f;
		for ( int i = 0; i < Lights.Length; ++i )
		{
			ref var light = ref _hazards[i];
			if ( !light.IsValid() )
			{
				if ( !blink || Renderer.GetAttachmentObject( Lights[i] ) is not { IsValid: true } anchor ) continue;
				var glow = new GameObject( anchor, false, "Hazard" ) { NetworkMode = NetworkMode.Never };
				light = glow.AddComponent<MapSprite>();
				light.Mount = "hl2";
				light.MaterialPath = "materials/sprites/light_glow01.vmt";
				light.RenderMode = 9; // kRenderWorldGlow
				light.NoDissipation = true;
				light.GlowFadeTime = 0.1f;
				light.GlowOwner = GameObject;
				light.Tint = i < 2 ? Color.Red : new Color( 1, 220 / 255f, 40 / 255f );
				glow.Enabled = true;
			}
			light.StartOn = blink;
		}
	}
}
