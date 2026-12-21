namespace Quake;

partial class MapBuilder
{
	private void AddCopperState( GameObject world, BSP.Entity entity )
	{
		if ( string.IsNullOrEmpty( entity.TargetName ) ) return;
		int flags = entity.SpawnFlags;
		var go = new GameObject( world, true, entity.TargetName ) { WorldPosition = entity.Position };
		var state = go.AddComponent<Mods.Copper.TargetState>();
		state.Map = runes;
		state.Value = entity.GetFloat( "state" );
		state.Maximum = entity.GetInt( "count" );
		state.Cooperative = mode == MatchMode.Cooperative;
		state.Compare = (flags & 1) != 0;
		state.Inverse = (flags & 2) != 0;
		RegisterInput( entity.TargetName, state, nameof( state.Activate ), true );
		RegisterRemoval( entity.TargetName, state );
		if ( !state.Compare ) return;
		int style = entity.GetInt( "style" );
		state.Comparison = style is >= 1 and <= 5 ? style : 1;
		state.Delay = entity.GetFloat( "delay" );
		state.Message = entity.GetString( "message" );
		if ( !string.IsNullOrEmpty( state.Message ) && string.IsNullOrEmpty( entity.GetString( "noise" ) ) )
			state.MessageSound = Host.AssetPath( PakDir, "sound/misc/talk.wav", "vsnd" );
		Wire( entity, action => state.Output = action, includeDelay: false );
		if ( entity.GetString( "include" ) is { Length: > 0 } name )
			wiring.Add( () =>
			{
				if ( inputs.TryGetValue( name, out var candidates ) ) state.Source = candidates[0].Target;
				else if ( removals.TryGetValue( name, out var objects ) ) state.Source = objects[0];
			} );
	}
}
