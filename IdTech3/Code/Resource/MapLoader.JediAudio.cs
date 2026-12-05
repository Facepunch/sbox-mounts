using IdTech3.Formats;
using IdTech3.jedi;

namespace IdTech3;

sealed partial class MapLoader
{
	private JediMapSoundscape jediSoundscape;

	private void SetupJediAmbience( GameObject world )
	{
		jediSoundscape = null;
		if ( _game.Mount is not jedi.JediMount academy )
			return;

		var child = new GameObject( world, true, "Academy ambience" );
		var audio = child.AddComponent<JediMapAudio>();
		audio.Global = true;
		audio.Volume = .45f;
		jediSoundscape = child.AddComponent<JediMapSoundscape>();
		jediSoundscape.MountIdent = _game.Ident;
		jediSoundscape.CurrentSet = _bsp.WorldSpawn.Get( "soundSet", "default" );
		jediSoundscape.Ambience = audio;
		JediMapAudio.SpawnMusic( world, _bsp.WorldSpawn.Get( "music" ), academy.ResolveMountedMapSound );
	}

	private void SpawnJediLocalAmbience( Entity entity )
	{
		if ( _game.Mount is not jedi.JediMount academy ||
			entity.BrushModel > 0 || entity.ClassName?.StartsWith( "trigger_", StringComparison.OrdinalIgnoreCase ) == true ||
			entity.Get( "soundSet" ) is not { Length: > 0 } name ||
			!academy.MapSoundSets.TryGetValue( name, out var set ) || set.Kind == JediSoundSetKind.Brush ||
			(entity.ClassName == "fx_runner" && (entity.Int( "spawnflags" ) & 1) != 0) )
			return;

		var go = new GameObject( true, $"Ambience: {set.Name}" ) { WorldPosition = Pos( entity ) };
		var audio = go.AddComponent<JediMapAudio>();
		audio.Global = set.Radius < 0;
		audio.AmbientFalloff = !audio.Global;
		audio.Radius = set.Radius > 0 ? set.Radius : 250;
		audio.Volume = .65f;
		JediMapSoundscape.ApplySet( audio, set, academy.ResolveMountedMapSound );
	}
}
