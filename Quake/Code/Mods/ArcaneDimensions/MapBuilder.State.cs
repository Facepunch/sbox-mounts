namespace Quake;

partial class MapBuilder
{
	private readonly Dictionary<string, List<Component>> stateTargets = new( System.StringComparer.Ordinal );

	private readonly Dictionary<string, List<SwitchableWall>> frameTargets = new( System.StringComparer.Ordinal );
	private readonly Dictionary<string, List<(Component Target, string Method)>> resetTargets = new( System.StringComparer.Ordinal );
	private readonly HashSet<string> resetNames = new( System.StringComparer.Ordinal );

	private void AddDoorReset( BSP.Entity entity, Sandbox.Mapping.Door door )
	{
		var reset = door.GameObject.AddComponent<Mods.ArcaneDimensions.DoorReset>();
		reset.Door = door;
		reset.RestPosition = door.LocalPosition;
		RegisterReset( entity.TargetName, reset, nameof( reset.Activate ) );
		wiring.Add( () =>
		{
			reset.RequiresKey = door.IsLocked;
			door.OnOpen ??= new Doo();
			door.OnOpen.Body.Insert( 0, Invoke( reset, nameof( reset.RestoreMotion ) ) );
		} );
	}

	private void RegisterReset( string name, Component target, string method )
	{
		if ( string.IsNullOrEmpty( name ) ) return;
		if ( !resetTargets.TryGetValue( name, out var targets ) ) resetTargets[name] = targets = [];
		targets.Add( (target, method) );
	}

	private Mods.ArcaneDimensions.EntitySwitch AddEntitySwitch( BSP.Entity entity, bool on, bool toggleOnUse, params Component[] controls )
	{
		foreach ( var component in controls ) component.Enabled = on;
		if ( string.IsNullOrEmpty( entity.TargetName ) ) return null;

		var go = controls[0].GameObject;
		go.NetworkMode = NetworkMode.Object;
		var state = go.AddComponent<Mods.ArcaneDimensions.EntitySwitch>();
		state.Controls = controls;
		state.IsOn = on;
		RegisterStateTarget( entity.TargetName, state );
		if ( toggleOnUse ) RegisterInput( entity.TargetName, state, nameof( state.Toggle ) );
		return state;
	}

	private void RegisterStateTarget( string name, Component target )
	{
		if ( string.IsNullOrEmpty( name ) ) return;
		if ( !stateTargets.TryGetValue( name, out var targets ) ) stateTargets[name] = targets = [];
		targets.Add( target );
	}

	private void AddStateRelay( GameObject world, BSP.Entity entity )
	{
		var relay = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<MapTrigger>();
		relay.Wait = entity.GetFloat( "wait" );
		RegisterRemoval( entity.TargetName, relay );
		RegisterInput( entity.TargetName, relay, nameof( relay.Activate ), passUser: true );
		wiring.Add( () =>
		{
			var blocks = new List<Doo.Block>();
			var method = entity.TypeName == "trigger_entitystate_on"
				? nameof( MapTrigger.TurnOn ) : nameof( MapTrigger.TurnOff );
			void Add( string name )
			{
				if ( name is null ) return;
				if ( entity.TypeName == "trigger_entitystate_reset" )
				{
					if ( resetTargets.TryGetValue( name, out var resets ) )
						foreach ( var reset in resets ) blocks.Add( Invoke( reset.Target, reset.Method ) );
					return;
				}
				if ( entity.TypeName == "trigger_entitystate_aframe" )
				{
					if ( !frameTargets.TryGetValue( name, out var frames ) ) return;
					string frameMethod = entity.GetFloat( "state" ) == 0 ? nameof( SwitchableWall.SetNormal ) : nameof( SwitchableWall.SetAlternate );
					foreach ( var frame in frames ) blocks.Add( Invoke( frame, frameMethod ) );
					return;
				}
				if ( !stateTargets.TryGetValue( name, out var targets ) ) return;
				foreach ( var state in targets ) blocks.Add( Invoke( state, method ) );
			}
			Add( entity.GetString( "target" ) );
			Add( entity.GetString( "target2" ) );
			if ( blocks.Count == 0 ) return;
			float delay = entity.GetFloat( "delay" );
			if ( delay > 0 ) blocks.Insert( 0, new Doo.DelayBlock { Seconds = new Doo.LiteralExpression { LiteralValue = delay } } );
			relay.OnTriggered = new Doo { Body = blocks };
		} );
	}

}
