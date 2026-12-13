namespace Quake;

partial class MapBuilder
{
	private void AddArcaneWall( BSP.Entity entity, ModelRenderer brush, Collider solid = null )
	{
		int flags = entity.SpawnFlags;
		bool alternate = (flags & 2) != 0 || entity.GetInt( "frame" ) != 0;
		bool switchable = brush.Model.MaterialGroupCount >= 2;
		if ( alternate && switchable ) brush.MaterialGroup = "Alternate";
		if ( (flags & 32) != 0 ) return;

		bool startsOff = (flags & 64) != 0;
		var state = AddEntitySwitch( entity, !startsOff, false, solid.IsValid() ? [brush, solid] : [brush] );
		if ( !state.IsValid() ) return;
		state.AwaitingFirstUse = startsOff;
		var wall = brush.GameObject.AddComponent<Mods.ArcaneDimensions.Wall>();
		wall.State = state;
		if ( switchable )
		{
			wall.Frames = brush.GameObject.AddComponent<SwitchableWall>();
			wall.Frames.Alternate = alternate;
			if ( !frameTargets.TryGetValue( entity.TargetName, out var frames ) ) frameTargets[entity.TargetName] = frames = [];
			frames.Add( wall.Frames );
		}
		RegisterInput( entity.TargetName, wall, nameof( wall.Activate ) );
	}
}
