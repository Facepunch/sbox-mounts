using Button = Sandbox.Mapping.Button;
using Door = Sandbox.Mapping.Door;

namespace Quake;

partial class MapBuilder
{
	private void AddDoorRelay( BSP.Entity entity, GameObject world )
	{
		var target = entity.GetString( "target" );
		if ( string.IsNullOrEmpty( target ) ) return;
		var relay = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<MapTrigger>();
		RegisterInput( entity.TargetName, relay, nameof( relay.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, relay );

		int flags = entity.SpawnFlags & 3;
		wiring.Add( () =>
		{
			if ( !inputs.TryGetValue( target, out var targets ) ) return;
			var blocks = new List<Doo.Block>();
			foreach ( var (component, _, _) in targets )
			{
				var method = (component, flags) switch
				{
					(Door, 0) => nameof( Door.Toggle ),
					(Door, 1) => nameof( Door.Open ),
					(Door, 2) => nameof( Door.Close ),
					(Button, 0) => nameof( Button.Toggle ),
					(Button, 1) => nameof( Button.TurnOn ),
					(Button, 2) => nameof( Button.TurnOff ),
					_ => null
				};
				if ( method is not null ) blocks.Add( Invoke( component, method, passUser: flags != 2 ) );
			}
			if ( blocks.Count > 0 ) relay.OnTriggered = new Doo { Body = blocks };
		} );
	}
}
