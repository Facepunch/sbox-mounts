namespace Quake;

partial class MapBuilder
{
	private void AddHipnoticRubble( BSP.Entity entity, GameObject world )
	{
		int[] variants = entity.TypeName switch
		{
			"func_rubble1" => [1],
			"func_rubble2" => [3],
			"func_rubble3" => [2],
			_ => [1, 2, 3]
		};
		var models = variants.Select( i => Host.AssetPath( PakDir, $"progs/rubble{i}.mdl", "vmdl" ) )
			.Where( path => path is not null ).Select( path => Model.Load( path ) ).Where( model => model is { IsError: false } ).ToArray();
		if ( models.Length == 0 ) return;

		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var rubble = go.AddComponent<Mods.Hipnotic.Rubble>();
		rubble.Models = models;
		rubble.Count = System.Math.Max( 1, (int)System.MathF.Ceiling( entity.GetFloat( "count" ) ) );
		rubble.HitSound = Host.AssetPath( PakDir, "sound/zombie/z_hit.wav", "vsnd" );
		RegisterInput( entity.TargetName, rubble, nameof( rubble.Activate ) );
		RegisterRemoval( entity.TargetName, rubble );
	}
}
