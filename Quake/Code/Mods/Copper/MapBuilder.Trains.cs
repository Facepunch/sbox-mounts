using Quake.Mods.Copper;

namespace Quake;

partial class MapBuilder
{
	private readonly Dictionary<string, List<PathCorner>> copperCorners = [];

	private PathCorner[] CopperDestinations( BSP.Entity entity )
	{
		var route = new List<PathCorner>();
		foreach ( var key in CopperTargetKeys )
			if ( entity.GetString( key ) is { Length: > 0 } name && copperCorners.TryGetValue( name, out var matches ) )
				route.AddRange( matches );
		return route.ToArray();
	}

	private void AddCopperPathCorners( BSP.File file, GameObject world )
	{
		foreach ( var entity in file.Entities )
		{
			if ( entity.TypeName != "path_corner" || string.IsNullOrEmpty( entity.TargetName ) ) continue;
			var go = new GameObject( world, true, entity.TargetName ) { WorldPosition = entity.Position };
			var corner = go.AddComponent<PathCorner>();
			if ( !copperCorners.TryGetValue( entity.TargetName, out var group ) ) copperCorners[entity.TargetName] = group = [];
			group.Add( corner );
			corner.Wait = entity.GetFloat( "wait" );
			if ( corner.Wait == 0 ) corner.Wait = entity.GetFloat( "pausetime" );
			corner.Speed = entity.GetFloat( "speed" );
			corner.Yaw = entity.Angles.yaw;
			RegisterRemoval( entity.TargetName, corner );
			Wire( entity, action => corner.Arrival = action );
			wiring.Add( () =>
			{
				corner.Next = CopperDestinations( entity );
				if ( entity.GetString( "target" ) is { Length: > 0 } name && copperCorners.TryGetValue( name, out var targets ) )
					corner.PatrolTargets = targets.ToArray();
			} );
		}
	}

	private void AddCopperTrain( GameObject go, BSP.Entity entity, Vector3 offset )
	{
		var starts = CopperDestinations( entity );
		if ( starts.Length == 0 ) return;
		go.NetworkMode = NetworkMode.Object;
		go.WorldPosition = starts[0].WorldPosition + offset;
		var train = go.AddComponent<BranchingTrain>();
		train.Starts = starts;
		train.Offset = offset;
		train.Automatic = string.IsNullOrEmpty( entity.TargetName );
		train.InheritSpeed = (entity.SpawnFlags & 1) != 0;
		train.Speed = entity.GetFloat( "speed" );
		if ( train.Speed <= 0 ) train.Speed = 100;
		train.Pause = entity.GetFloat( "pausetime" ) switch { -1 => 0, 0 => 0.1f, var wait => wait };
		var (move, stop) = entity.GetInt( "sounds" ) switch
		{
			1 => ("plats/train1.wav", "plats/train2.wav"),
			2 => ("plats/plat1.wav", "plats/plat2.wav"),
			_ => (entity.GetString( "noise1" ), entity.GetString( "noise" ))
		};
		if ( !string.IsNullOrEmpty( move ) ) train.MoveSound = BuildSoundEvent( $"sound/{move}" );
		if ( !string.IsNullOrEmpty( stop ) ) train.StopSound = BuildSoundEvent( $"sound/{stop}" );
		RegisterInput( entity.TargetName, train, nameof( train.Activate ) );
	}
}
