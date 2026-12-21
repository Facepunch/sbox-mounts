namespace Quake;

partial class MapBuilder
{
	private readonly Dictionary<string, Mods.Rogue.LightningTrail> trailTargets = [];

	private void AddLightningTrail( BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
		{ WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
		var node = go.AddComponent<Mods.Rogue.LightningTrail>();
		var flags = entity.SpawnFlags;
		node.Kind = entity.TypeName switch
		{
			"ltrail_start" => Mods.Rogue.LightningTrail.NodeType.Start,
			"ltrail_relay" => Mods.Rogue.LightningTrail.NodeType.Relay,
			_ => Mods.Rogue.LightningTrail.NodeType.End
		};
		node.Toggle = (flags & 1) != 0;
		node.StartOn = (flags & 2) != 0;
		node.Duration = entity.GetFloat( "weapon" );
		node.ChainDelay = entity.GetFloat( "frags" );
		node.Damage = entity.GetFloat( "currentammo" );
		if ( node.Kind != Mods.Rogue.LightningTrail.NodeType.End )
		{
			if ( Host.AssetPath( PakDir, "progs/bolt2.mdl", "vmdl" ) is { } path ) node.Bolt = Model.Load( path );
			node.Sound = Host.AssetPath( PakDir, "sound/weapons/lhit.wav", "vsnd" );
			if ( entity.GetString( "target" ) is { Length: > 0 } name )
				wiring.Add( () => node.Endpoint = trailTargets.GetValueOrDefault( name ) );
		}
		if ( !string.IsNullOrEmpty( entity.TargetName ) ) trailTargets.TryAdd( entity.TargetName, node );
		RegisterInput( entity.TargetName, node, nameof( node.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, node );
		Wire( entity, action => node.OnChain = action );
	}
}
