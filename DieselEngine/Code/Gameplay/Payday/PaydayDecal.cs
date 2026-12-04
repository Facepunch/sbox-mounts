namespace Diesel;

/// <summary>Reusable original atlas decal; native projection with bounded cosmetic lifetime.</summary>
[Title( "PAYDAY Decal" ), Group( "PAYDAY" )]
public sealed class PaydayDecal : Component
{
	[Property] public string DecalName { get; set; } = "bullet_hit_concrete";
	[Property] public bool Permanent { get; set; }
	Decal decal;
	float age, sustain, release;
	int generation;
	bool initialized;

	/// <summary>Project an original material/event response. Blank responses intentionally return null.</summary>
	public static async Task<GameObject> Project( Scene scene, string material, string eventName, Vector3 position, Vector3 normal )
	{
		if ( !scene.IsValid() || normal.LengthSquared < .001f ) return null;
		var mount = await Sandbox.Mounting.Directory.Mount( "payday" ) as PaydayMount;
		if ( !scene.IsValid() ) return null;
		var response = mount.DecalCatalog.Responses.FirstOrDefault( r => r.Material == material && r.Event == eventName );
		if ( response is null || !mount.DecalCatalog.Entries.ContainsKey( response.Decal ) ) return null;
		using var scope = scene.Push();
		var go = new GameObject( scene, false, response.Decal ) { NetworkMode = NetworkMode.Never };
		go.WorldPosition = position;
		go.WorldRotation = Rotation.LookAt( -normal.Normal );
		go.AddComponent<PaydayDecal>().DecalName = response.Decal;
		go.Enabled = true;
		return go;
	}

	protected override async void OnEnabled()
	{
		int token = ++generation;
		initialized = false;
		try
		{
			var mount = await Sandbox.Mounting.Directory.Mount( "payday" ) as PaydayMount;
			if ( !IsValid || !Enabled || token != generation ) return;
			if ( !mount.DecalCatalog.Entries.TryGetValue( DecalName, out var entry ) ) throw new InvalidDataException( $"Unknown decal {DecalName}" );
			if ( Scene.GetAllComponents<PaydayDecal>().Count() > 200 ) { GameObject.Destroy(); return; }
			int variant = Game.Random.Int( 0, entry.Rects.Length - 1 );
			var definition = await ResourceLibrary.LoadAsync<DecalDefinition>( $"mount://payday/decals/{DecalName}/{variant}.decal" );
			if ( !IsValid || !Enabled || token != generation ) return;
			if ( definition is null ) throw new InvalidDataException( $"Missing decal definition {DecalName}" );
			age = 0; sustain = Math.Max( 0, entry.Sustain ); release = Math.Max( 0, entry.Release );
			decal = GameObject.AddComponent<Decal>( false );
			decal.Decals = [definition];
			var size = Vector3.Lerp( entry.MinSize, entry.MaxSize, Game.Random.Float() );
			decal.Size = new Vector2( size.x / definition.Width, size.y / definition.Height );
			decal.Depth = size.z;
			decal.Rotation = new ParticleFloat( entry.MinRotation, entry.MaxRotation );
			decal.Transient = !Permanent;
			decal.SortLayer = 1;
			decal.Enabled = true;
			initialized = true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"PAYDAY decal {DecalName}: {e.Message}" );
			if ( IsValid && token == generation ) Enabled = false;
		}
	}
	protected override void OnUpdate()
	{
		if ( initialized && !decal.IsValid() ) { GameObject.Destroy(); return; }
		if ( !decal.IsValid() || Permanent ) return;
		age += Time.Delta;
		if ( age >= sustain + release ) { GameObject.Destroy(); return; }
		if ( age > sustain && release > 0 ) decal.ColorTint = Color.White.WithAlpha( 1 - (age - sustain) / release );
	}
	protected override void OnDisabled()
	{
		generation++;
		if ( decal.IsValid() ) decal.Destroy();
		decal = null;
	}
	protected override void OnDestroy() => OnDisabled();
}
