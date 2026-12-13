using System;

namespace Quake;

internal sealed partial class MapBuilder( GameMount Host, string PakDir, string FileName, Skill skill, MatchMode mode )
{
	private bool deathmatch => mode.IsDeathmatch();
	private BrushGeometry geometry;
	private GameObject campaign;
	private readonly List<PhysicsGroupDescription> _liquidPhysics = [];
	private readonly Dictionary<int, Model> _brushModels = [];

	private readonly List<PendingDoor> _doors = [];

	private bool IncludesEntity( BSP.Entity entity )
	{
		int flags = entity.SpawnFlags;
		if ( copperCampaign && (flags & (mode == MatchMode.Cooperative ? 8192 : 4096)) != 0 ) return false;
		if ( arcaneDimensions && (flags & 16) != 0 && entity.TypeName is ("func_wall" or "trigger_once" or "trigger_multiple") ) return false;
		if ( !deathmatch ) return Difficulty.Includes( skill, flags ) && entity.TypeName != "func_dm_only";
		if ( stockProgram && entity.TypeName == "air_bubbles" ) return false;
		return (flags & 2048) == 0 && entity.TypeName?.StartsWith( "monster_", System.StringComparison.Ordinal ) != true;
	}

	internal sealed record Resources( BrushGeometry Geometry, Model World, Dictionary<int, Model> Brushes, List<PhysicsGroupDescription> Liquids );

	internal Resources Build()
	{
		var file = Host.ReadBsp( PakDir, FileName, readLiquids: true );

		// Filter once so target lookups and auxiliary passes see the same entities as spawning.
		file.Entities.RemoveAll( entity => entity.TypeName != "worldspawn" && !IncludesEntity( entity ) );

		var world = new GameObject( true, "worldspawn" );
		campaign = new GameObject( world, true, "Campaign" ) { NetworkMode = NetworkMode.Object };
		var worldspawn = file.Entities.First();
		AddMapFog( world, file );
		if ( Host.MusicPath( PakDir, worldspawn.GetInt( "sounds" ) ) is { } music )
			campaign.AddComponent<MapMusic>().Track = music;
		var skyName = worldspawn.GetString( "sky" );
		if ( string.IsNullOrWhiteSpace( skyName ) ) skyName = worldspawn.GetString( "_sky" );
		var skyMaterial = Host.SkyPath( PakDir, skyName ) is { } path ? Material.Load( path ) : null;
		var hasSky = skyMaterial is not null && !skyMaterial.IsError;
		if ( hasSky )
		{
			var sky = new GameObject( world, false, "Sky" );
			var skybox = sky.AddComponent<SkyBox2D>();
			skybox.SkyIndirectLighting = false;
			skybox.SkyMaterial = skyMaterial;
			sky.Enabled = true;
		}

		geometry = new BrushGeometry( Host, PakDir, FileName, hasSky, variant: $"/{skill}_{mode}" );
		var parts = new List<BrushGeometry.Part> { new( file.Models[0], default, true ) };
		file.Entities.RemoveAll( entity =>
		{
			if ( entity.TypeName is not ("func_wall" or "func_illusionary") || !string.IsNullOrEmpty( entity.TargetName )
				|| entity.GetInt( "frame" ) != 0 || (arcaneDimensions && (entity.SpawnFlags & 66) != 0)
				|| entity.GetString( "model" ) is not { Length: > 1 } name || name[0] != '*'
				|| !int.TryParse( name.AsSpan( 1 ), out int id ) || id <= 0 || id >= file.Models.Length ) return false;
			parts.Add( new( file.Models[id], entity.Position, entity.TypeName == "func_wall" ) );
			return true;
		} );
		var worldModel = geometry.BuildWorldModel( file, world, parts: parts );
		if ( worldModel is null ) return null;

		world.AddComponent<ModelRenderer>().Model = worldModel;

		world.Tags.Add( "world" );
		var collider = world.AddComponent<PhysicsCollider>();
		collider.Physics = geometry.WorldPhysics;
		collider.Static = true;

		if ( file.LiquidRoot != -1 )
		{
			var liquids = world.AddComponent<LiquidMap>();
			string Sound( string name ) => Host.AssetPath( PakDir, $"sound/{name}.wav", "vsnd" );
			liquids.EnterWater = Sound( "player/inh2o" );
			liquids.EnterLava = Sound( "player/inlava" );
			liquids.EnterSlime = Sound( "player/slimbrn2" );
			liquids.LeaveWater = Sound( "misc/outwater" );
			liquids.Gasp = Sound( "player/gasp1" );
			liquids.GaspUrgent = Sound( "player/gasp2" );
			liquids.Tree.Nodes = file.LiquidNodes;
			liquids.Root = file.LiquidRoot;
			liquids.Bounds = new BBox( file.Models[0].Mins, file.Models[0].Maxs ).Grow( 1 );
			var volumes = new Dictionary<(LiquidMap.Liquid Kind, Vector3 Cell), PhysicsBodyBuilder>();
			LiquidHulls.Build( liquids.Tree.Nodes, liquids.Root, liquids.Bounds, (kind, bounds, points) =>
			{
				var center = points is null ? bounds.Center : points[0];
				var cell = (Vector3)BrushGeometry.Cell( center, 512 ) * 512;
				if ( !volumes.TryGetValue( (kind, cell), out var builder ) )
					volumes[(kind, cell)] = builder = new();
				if ( points is null ) builder.AddBox( bounds.Size * 0.5f, new Transform( center - cell ) );
				else
				{
					for ( int i = 0; i < points.Count; i++ ) points[i] -= center;
					builder.AddHull( System.Runtime.InteropServices.CollectionsMarshal.AsSpan( points ), new Transform( center - cell ) );
				}
			} );
			foreach ( var ((kind, cell), builder) in volumes )
			{
				var volume = new GameObject( world, false, kind.ToString() ) { LocalPosition = cell };
				volume.Tags.Add( "water" );
				if ( kind == LiquidMap.Liquid.Slime ) volume.Tags.Add( "slime" );
				if ( kind == LiquidMap.Liquid.Lava ) volume.Tags.Add( "lava" );
				var trigger = volume.AddComponent<PhysicsCollider>();
				trigger.Physics = PhysicsGroupDescription.Create( $"{geometry.WorldModelName}/liquid{_liquidPhysics.Count}.vphys", [builder] );
				_liquidPhysics.Add( trigger.Physics );
				trigger.IsTrigger = true;
				trigger.Static = true;
				volume.Enabled = true;
			}
		}

		SpawnEntities( file, world );
		geometry.ReleaseFaceSurfaces();
		return new( geometry, worldModel, _brushModels, _liquidPhysics );
	}
}
