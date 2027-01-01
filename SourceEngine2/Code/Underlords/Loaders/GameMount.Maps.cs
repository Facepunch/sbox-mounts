using Sandbox;
using System.Collections.Generic;

namespace SourceEngine2.Underlords;

sealed partial class GameMount
{
	protected override string ResolveMapEntity( string name ) =>
		name is "info_player_start_goodguys" or "info_player_start_badguys" ? "info_player_start" : name;

	protected override void ConfigureEnvironment( GameObject world, IReadOnlyList<MapLoader.ObjectEntry> entities, string path )
	{
		foreach ( var entity in entities )
		{
			if ( entity.TypeName != "env_global_light" ) continue;
			var color = entity.GetValue( "ao_gradient_bottom_color", Color.White );
			if ( color != Color.White ) world.AddComponent<HeightGradient>().BottomColor = color;
			break;
		}
	}
}
