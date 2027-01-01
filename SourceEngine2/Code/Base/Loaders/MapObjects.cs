using Sandbox;
using Sandbox.Animation;
using Sandbox.Mapping;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

// Only needed while building the scene. Resolve forward references before serialization.
sealed partial class MapObjects( GameObject playerClip )
{
	readonly Dictionary<string, GameObject> named = new( StringComparer.OrdinalIgnoreCase );
	readonly List<(GameObject Child, string Parent)> children = [];
	readonly HashSet<GameObject> networked = [];
	readonly List<(Door Door, string Slave)> doors = [];
	readonly record struct Output( MapLoader.ObjectEntry Source, string Event, string Target, string Input, string Parameter, float Delay );
	readonly List<Output> outputs = [];
	readonly List<Button> buttons = [];

	public void Register( MapLoader.ObjectEntry entity, GameObject go )
	{
		if ( !string.IsNullOrEmpty( entity.TargetName ) ) named.TryAdd( entity.TargetName, go );
		if ( !string.IsNullOrEmpty( entity.ParentName ) ) children.Add( (go, entity.ParentName) );
	}

	public void Network( GameObject go ) => networked.Add( go );

	public void AddOutputs( MapLoader.ObjectEntry entity, object[] connections )
	{
		if ( entity.TypeName is not ("func_button" or "func_door_rotating" or "prop_dynamic" or "trigger_once" or "logic_relay" or "logic_timer" or "logic_case" or "math_counter" or "path_track") ) return;
		foreach ( var connection in connections.OfType<KV>() )
		{
			if ( connection.GetValueOrDefault( "m_targetName" ) is not string target ) continue;
			outputs.Add( new Output( entity, connection.GetValueOrDefault( "m_outputName" ) as string, target,
				connection.GetValueOrDefault( "m_inputName" ) as string, connection.GetValueOrDefault( "m_overrideParam" ) as string,
				Convert.ToSingle( connection.GetValueOrDefault( "m_flDelay" ) ) ) );
		}
	}

	public void AddDoor( Door door, string slave )
	{
		if ( !string.IsNullOrEmpty( slave ) ) doors.Add( (door, slave) );
	}

	public void AddButton( Button button ) => buttons.Add( button );

	public void Connect( GameObject world, IReadOnlyList<MapLoader.ObjectEntry> entities )
	{
		if ( movers.Count > 0 ) ConnectMovers( world, entities );
		ApplySpawnOutputs();
		foreach ( var link in outputs )
		{
			if ( link.Source.TypeName == "logic_timer" && link.Event == "OnTimer" && link.Input == "Add" && link.Parameter == "1" )
				ConnectLightSequence( link );

			if ( link.Source.TypeName == "func_door_rotating" && link.Event == "OnFullyClosed" && link.Input == "Unlock" && link.Delay == 0 )
			{
				ConnectInterlock( link );
				continue;
			}

			if ( link.Source.TypeName != "trigger_once" || link.Event is not ("OnTrigger" or "OnStartTouch") || link.Input != "Open" ) continue;
			if ( named.TryGetValue( link.Target, out var target ) && target.GetComponent<Door>() is { } door &&
				CreateTrigger( world, link.Source ) is { } trigger ) trigger.Door = door;
		}

		foreach ( var (child, name) in children )
		{
			if ( !named.TryGetValue( name, out var parent ) || parent == child || parent.IsDescendant( child ) ) continue;
			child.SetParent( parent, keepWorldPosition: true );
		}

		foreach ( var entity in entities )
			if ( entity.TypeName is "phys_hinge" or "phys_ballsocket" or "phys_keepupright" && !entity.GetValue<bool>( "startdisabled" ) )
				ConnectJoint( world, entity );

		foreach ( var button in buttons )
		{
			button.OnPressed = CreateActions( button.GameObject.Name );
			if ( !button.AutoReset ) ConnectButtonAnimation( button );
		}

		// Spawn each dynamic hierarchy separately from the static world in the scene snapshot.
		foreach ( var go in networked )
		{
			var root = go;
			while ( root.Parent != world && root.Parent != world.Scene ) root = root.Parent;
			if ( root.Parent == world ) root.Parent = world.Scene;
			root.NetworkMode = NetworkMode.Object;
		}

		foreach ( var (door, slave) in doors )
			if ( named.TryGetValue( slave, out var go ) && go != door.GameObject )
				door.LinkedDoor = go.GetComponent<Door>();
	}

	// Relays can hide an object as the map spawns, such as a stand-in that's only there for the cubemaps, and show others.
	void ApplySpawnOutputs()
	{
		var shown = new Dictionary<string, bool>( StringComparer.OrdinalIgnoreCase );
		var triggered = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var queue = new PriorityQueue<Output, (float Time, int Order)>();
		int order = 0;
		foreach ( var output in outputs )
			if ( output.Event == "OnSpawn" && IsRelay( output ) ) queue.Enqueue( output, (output.Delay, order++) );

		while ( queue.TryDequeue( out var output, out var at ) )
		{
			if ( output.Input is "Enable" or "Disable" ) shown[output.Target] = output.Input == "Enable";
			if ( output.Input != "Trigger" || !triggered.Add( output.Target ) ) continue;
			foreach ( var next in outputs )
				if ( next.Event == "OnTrigger" && IsRelay( next ) && string.Equals( next.Source.TargetName, output.Target, StringComparison.OrdinalIgnoreCase ) )
					queue.Enqueue( next, (at.Time + next.Delay, order++) );
		}

		foreach ( var (name, visible) in shown )
		{
			if ( visible || !named.TryGetValue( name, out var go ) ) continue;
			if ( go.GetComponent<ModelRenderer>() is { } renderer ) renderer.Enabled = false;
			if ( go.GetComponent<Light>() is { } light ) light.Enabled = false;
		}

		static bool IsRelay( Output output ) => output.Source.TypeName == "logic_relay" && !output.Source.GetValue<bool>( "startdisabled" );
	}

	// Projectors use a repeating counter to switch between separate lights. Each
	// case turns off the previous light before turning on its own.
	void ConnectLightSequence( Output timer )
	{
		var interval = timer.Source.GetValue<float>( "refiretime" );
		if ( !(interval > 0) || timer.Source.GetValue<bool>( "startdisabled" ) || timer.Source.GetValue<bool>( "userandomtime" ) ) return;

		var counter = outputs.Find( x => x.Source.TypeName == "math_counter" && x.Source.TargetName == timer.Target
			&& x.Event == "OutValue" && x.Input == "InValue" );
		if ( counter.Event is null || counter.Source.GetValue<bool>( "startdisabled" ) || counter.Source.GetValue<float>( "startvalue" ) != 0 ) return;
		if ( !outputs.Exists( x => x.Source.TargetName == timer.Target && x.Event == "OnHitMax"
			&& x.Target == timer.Target && x.Input == "SetValueNoFire" && x.Parameter == "0" ) ) return;

		var cases = outputs.Where( x => x.Source.TypeName == "logic_case" && x.Source.TargetName == counter.Target ).ToArray();
		var steps = cases.Where( x => x.Input == "Enable" ).OrderBy( x => x.Event ).ToArray();
		if ( steps.Length < 2 || steps.Length != counter.Source.GetValue<float>( "max" ) ) return;

		var lights = new Light[steps.Length];
		for ( int i = 0; i < steps.Length; ++i )
		{
			var on = steps[i];
			var key = $"Case{i + 1:00}";
			if ( on.Event != $"On{key}" || on.Source.GetString( key ) != (i + 1).ToString() ) return;
			if ( on.Delay != steps[0].Delay || on.Delay < 0 || on.Delay >= interval ) return;
			var next = steps[(i + 1) % steps.Length];
			if ( !Array.Exists( cases, x => x.Event == next.Event && x.Input == "Disable" && x.Target == on.Target && x.Delay == 0 ) ) return;
			if ( !named.TryGetValue( on.Target, out var go ) || go.GetComponent<Light>() is not { } light ) return;
			lights[i] = light;
		}

		var sequence = lights[0].GameObject.AddComponent<LightSequence>();
		sequence.Lights = lights;
		sequence.Interval = interval;
		sequence.Delay = steps[0].Delay;
		foreach ( var light in lights ) light.Enabled = light == lights[0];
	}

	// Two interlocked relays alternate on successive presses. The button already
	// replicates that state, so only the transition clips need to be bound here.
	void ConnectButtonAnimation( Button button )
	{
		var name = button.GameObject.Name;
		var relays = outputs.Where( x => x.Source.TargetName == name &&
			x.Event == "OnPressed" && x.Input == "Trigger" && x.Delay == 0 ).Select( x => x.Target ).ToArray();
		if ( relays.Length != 2 ) return;
		var transitions = outputs.Where( x => x.Source.TypeName == "logic_relay" && relays.Contains( x.Source.TargetName ) &&
			x.Event == "OnTrigger" && x.Input == "SetAnimationNotLooping" && x.Delay == 0 ).ToArray();
		if ( transitions.Length != 2 || transitions[0].Target != transitions[1].Target ) return;
		var on = transitions.FirstOrDefault( x => !x.Source.GetValue<bool>( "startdisabled" ) );
		var off = transitions.FirstOrDefault( x => x.Source.GetValue<bool>( "startdisabled" ) );
		if ( on.Event is null || off.Event is null ) return;
		Output Enable( Output from, Output to ) => outputs.Find( x => x.Source.TargetName == from.Source.TargetName &&
			x.Event == "OnTrigger" && x.Input == "Enable" && x.Target == to.Source.TargetName );
		var enable = Enable( on, off );
		if ( enable.Event is null || Enable( off, on ).Event is null ) return;

		if ( !named.TryGetValue( on.Target, out var target ) || target == button.GameObject ) return;
		var model = target.GetComponent<Prop>()?.Model ?? target.GetComponent<SkinnedModelRenderer>()?.Model;
		if ( model is not { BoneCount: > 0 } ) return;
		var path = model.ResourcePath;
		if ( Graph.Load( $"{path}/{on.Parameter}.once.ag" ) is not { IsError: false } press ||
			Graph.Load( $"{path}/{off.Parameter}.once.ag" ) is not { IsError: false } release ) return;
		var animation = target.AddComponent<ButtonAnimation>();
		animation.Button = button;
		animation.On = press;
		animation.Off = release;
		if ( button.Move ) return;
		button.AnimationTime = enable.Delay;

		// A non-solid use volume that dies with the prop can share its lifetime.
		if ( button.GetComponent<Collider>() is { IsTrigger: true } && !target.IsDescendant( button.GameObject ) &&
			outputs.Exists( x => x.Source.TargetName == on.Target && x.Event == "OnBreak" && x.Input == "Kill" && x.Target == name && x.Delay == 0 ) )
			button.GameObject.SetParent( target, keepWorldPosition: true );
	}

	// A door and its latch can each prevent the other from moving until fully closed.
	void ConnectInterlock( Output unlock )
	{
		if ( string.IsNullOrEmpty( unlock.Source.TargetName ) || !named.TryGetValue( unlock.Source.TargetName, out var source ) ||
			!named.TryGetValue( unlock.Target, out var target ) || target == source ) return;
		if ( source.GetComponent<Door>() is not { } door || target.GetComponent<Door>() is not { } other ) return;
		var command = outputs.Find( x => x.Source.TargetName == unlock.Source.TargetName && x.Target == unlock.Target &&
			x.Input == "Lock" && x.Delay == 0 && x.Event is "OnOpen" or "OnFullyOpen" );
		if ( command.Event is null ) return;
		var interlock = source.AddComponent<DoorInterlock>();
		interlock.Source = door;
		interlock.Other = other;
		interlock.WaitForOpen = command.Event == "OnFullyOpen";
	}

	// Compile direct movement outputs to normal button actions. Never invoke arbitrary map input names.
	Doo CreateActions( string name )
	{
		var blocks = new List<Doo.Block>();
		var actions = outputs.Where( x => x.Source.TargetName == name && x.Event == "OnPressed" && named.ContainsKey( x.Target ) );
		foreach ( var group in actions.GroupBy( x => x.Target ) )
		{
			if ( named[group.Key].GetComponent<Door>() is not { } door ) continue;
			var stroke = group.OrderBy( x => x.Delay ).ToArray();
			if ( stroke is [{ Input: "Open", Delay: 0 }, { Input: "Close" } close] && !door.IsUsable )
			{
				// LastUse starts on opening. The door handles the return stroke in simulation time.
				door.AutoClose = true;
				door.AutoCloseDelay = close.Delay;
			}
			else if ( stroke is not [{ Delay: 0 }] ) continue;

			var method = stroke[0].Input switch
			{
				"Open" => nameof( Door.Open ),
				"Close" => nameof( Door.Close ),
				"Toggle" => nameof( Door.Toggle ),
				_ => null
			};
			if ( method is null ) continue;
			blocks.Add( new Doo.InvokeBlock
			{
				InvokeType = Doo.InvokeType.Member,
				TargetComponent = new Doo.TargetComponent { Type = Doo.TargetComponent.TargetType.Direct, ComponentValue = door },
				Member = $"{typeof( Door ).FullName}.{method}",
				Arguments = method == nameof( Door.Close ) ? null : [new Doo.VariableExpression { VariableName = "user" }]
			} );
		}
		return blocks.Count > 0 ? new Doo { Body = blocks } : null;
	}
}
