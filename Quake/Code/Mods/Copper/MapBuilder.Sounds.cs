namespace Quake;

partial class MapBuilder
{
	private static float CopperAttenuation( BSP.Entity entity ) => entity.GetFloat( "distance" ) switch
	{
		0 => 3, 1 => 2, 2 => 1, 3 => 0, var distance => distance
	};

	private void AddCopperAmbience( BSP.Entity entity, string path, float defaultVolume )
	{
		float volume = entity.GetFloat( "volume" );
		if ( volume == 0 ) volume = entity.TypeName switch
		{
			"ambient_drone" => 0.55f, "ambient_drip" or "ambient_swamp1" => 0.75f,
			"ambient_light_buzz" => 0.85f, _ => defaultVolume
		};
		float attenuation = CopperAttenuation( entity );
		SpawnAmbientSound( entity, path, volume, attenuation == 0 ? -1 : attenuation );
	}

	private void AddCopperSound( GameObject world, BSP.Entity entity )
	{
		if ( string.IsNullOrEmpty( entity.TargetName ) ) return;
		var go = new GameObject( world, true, entity.TargetName ) { WorldPosition = entity.Position };
		var sound = go.AddComponent<Mods.Copper.SoundTarget>();
		var samples = new List<string>();
		for ( int i = 0; i <= 4; i++ )
		{
			var file = entity.GetString( i == 0 ? "noise" : $"noise{i}" );
			if ( string.IsNullOrEmpty( file ) && i > 0 ) break;
			samples.Add( string.IsNullOrEmpty( file ) ? null : Host.AssetPath( PakDir, $"sound/{file}", "vsnd" ) );
		}
		sound.Samples = samples.ToArray();
		sound.Volume = entity.GetNonZeroFloat( "volume", 1 );
		sound.Attenuation = CopperAttenuation( entity );
		sound.Delay = entity.GetFloat( "delay" );
		sound.Count = entity.GetInt( "count" );
		sound.Cooperative = mode == MatchMode.Cooperative;
		int flags = entity.SpawnFlags;
		sound.Shuffle = (flags & 1) != 0;
		sound.OnPlayer = (flags & 2) != 0;
		RegisterInput( entity.TargetName, sound, nameof( sound.Activate ), true );
		RegisterRemoval( entity.TargetName, sound );
	}
}
