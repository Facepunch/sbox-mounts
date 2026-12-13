using Quake.Mods.Hipnotic;

namespace Quake;

partial class MapBuilder
{
	private void AddHipnoticCounter( BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldTransform = entity.Transform };
		int count = (int)System.MathF.Floor( entity.GetFloat( "count" ) );
		if ( entity.TypeName == "func_oncount" )
		{
			var relay = go.AddComponent<OnCount>();
			relay.Count = System.Math.Max( count, 1 );
			RegisterInput( entity.TargetName, relay, nameof( relay.Activate ), passUser: true );
			RegisterRemoval( entity.TargetName, relay );
			Wire( entity, action => relay.OnMatch = action );
			return;
		}
		var counter = go.AddComponent<Counter>();
		counter.Limit = count > 0 ? count : 10;
		counter.Interval = entity.GetNonZeroFloat( "wait", 1 );
		counter.StartDelay = entity.GetFloat( "delay" );
		counter.Behavior = (Counter.Options)(entity.SpawnFlags & 127);
		RegisterInput( entity.TargetName, counter, nameof( counter.Activate ) );
		RegisterRemoval( entity.TargetName, counter );
		Wire( entity, action => counter.OnCount = action );
	}
}
