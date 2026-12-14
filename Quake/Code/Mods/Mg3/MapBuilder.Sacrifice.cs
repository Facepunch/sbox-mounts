using Quake.Mods.Mg3;
using Sandbox.Animation;

namespace Quake;

partial class MapBuilder
{
	private void AddSacrifice( BSP.Entity entity, GameObject world )
	{
		int flags = entity.SpawnFlags;
		bool floating = (flags & 2) != 0;
		string file = floating ? "progs/player_hanging.mdl" : "progs/player_hanging_animated.mdl";
		if ( Host.AssetPath( PakDir, file, "vmdl" ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		if ( floating ) go.AddComponent<ModelRenderer>().Model = model;
		else
		{
			var renderer = go.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = true;
			renderer.Animation.Graph = Graph.Load( $"{path}/5-75.loop.ag" );
		}
		var hull = go.AddComponent<BoxCollider>();
		hull.Center = Vector3.Down * 28;
		hull.Scale = new Vector3( 32, 32, 56 );
		var captive = go.AddComponent<Sacrifice>();
		captive.Protected = (flags & 1) != 0;
		captive.Floating = floating;
		captive.Gibs = new[] { "gib1", "gib2", "gib3" }.Select( name => Model.Load( Host.AssetPath( PakDir, $"progs/{name}.mdl", "vmdl" ) ) ).ToArray();
		captive.Sounds = new[] { "gib", "udeath" }.Select( name => Host.AssetPath( PakDir, $"sound/player/{name}.wav", "vsnd" ) ).ToArray();
		RegisterInput( entity.TargetName, captive, nameof( captive.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, captive );
		Wire( entity, action => captive.OnKilled = action );
	}

	private void AddSacrificeCounter( BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { NetworkMode = NetworkMode.Object };
		var counter = go.AddComponent<SacrificeCounter>();
		counter.Remaining = entity.GetNonZeroInt( "count", 2 );
		if ( (entity.SpawnFlags & 1) == 0 )
		{
			counter.Display = campaign.GetComponent<CenterMessage>();
			counter.Messages = Enumerable.Range( 0, 10 ).Select( i => CampaignText( "mg3_qc_sacricie_count_" +
				(i == 0 ? "complete" : i == 9 ? "more" : $"{i}_more") ) ).ToArray();
		}
		RegisterInput( entity.TargetName, counter, nameof( counter.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, counter );
		Wire( entity, action => counter.OnComplete = action );
	}
}
