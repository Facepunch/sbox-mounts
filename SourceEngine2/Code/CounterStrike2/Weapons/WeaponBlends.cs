using Sandbox.Animation;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.CounterStrike2;

// The arms and attached model share the same action transitions, even when their clips differ.
sealed class WeaponBlends
{
	internal const string InspectDraw = "WPN_INSPECT_USE_DRAW_VERSION";
	internal const string InspectFix = "WPN_INSPECT_USE_FIXUP_VERSION";

	internal readonly record struct Blend( float Duration, GraphBuilder.Easing Easing );
	readonly Dictionary<(string From, string To), Blend> routes = new();
	readonly Dictionary<string, float> remaining = new();

	internal static string State( string clip ) => clip switch
	{
		"idle" => "Idle",
		"draw" or "draw2" => "Deploying",
		"lookat01" => "Inspect",
		"reload" or "reload_empty" or "reload2" or "reload2_empty" => "Reload",
		"silencer_attach" => "SilencerOn",
		"silencer_detach" => "SilencerOff",
		"pullpin" => "Charge",
		"throw_overhand" or "throw_underhand" => "Throw",
		"plant" => "Plant",
		"inject" => "Inject",
		_ => "Attack"
	};

	internal bool TryInspect( string marker, out Blend blend ) => routes.TryGetValue( ("Deploying", marker), out blend );

	internal Blend QuietReload => routes.GetValueOrDefault( ("Reload0", "ReloadSilent0"), Between( "Reload", "ReloadSilent" ) );
	internal bool ResumeReload( out Blend blend ) => routes.TryGetValue( ("ReloadSilent", "Reload"), out blend );

	internal float BeltFade { get; private set; }

	internal float Lead( string action ) => remaining.GetValueOrDefault( action );

	internal Blend Between( string from, string to )
	{
		// Guns separate Attack from a nested machine containing all the other actions.
		if ( from == "Attack" && to == "Deploying" ) return default;
		if ( from == "Attack" && to != "Attack" && routes.TryGetValue( (from, "Actions"), out var exit ) ) return exit;
		if ( routes.TryGetValue( (from, to), out var direct ) ) return direct;
		if ( from is "Charge" or "ReadyToThrow" or "Throw" ) from = "Attack";
		if ( to is "Charge" or "ReadyToThrow" or "Throw" ) to = "Attack";
		return routes.GetValueOrDefault( (from, to) );
	}

	internal void Read( KV graph, string root, bool belt = false )
	{
		var nodes = graph.Items( "m_nodes" );
		var paths = graph.Items( "m_nodePaths" );
		var prefix = root + "/";
		int Index( KV node, string key ) => node?.GetValueOrDefault( key ) is { } value ? Convert.ToInt32( value ) : -1;
		KV Node( int i ) => (uint)i < nodes.Length ? nodes[i] as KV : null;
		string Name( int i ) => (uint)i < paths.Length && paths[i] is string path ? path[(path.LastIndexOf( '/' ) + 1)..] : null;

		for ( int i = 0; i < nodes.Length && i < paths.Length; i++ )
		{
			if ( paths[i] is not string path || nodes[i] is not KV node ) continue;
			if ( node.ContainsKey( "m_timedRemainingEvents" ) && path.StartsWith( prefix, StringComparison.Ordinal ) )
			{
				foreach ( var ev in node.Items( "m_timedRemainingEvents" ).OfType<KV>() )
				{
					if ( ev.GetValueOrDefault( "m_ID" ) as string is not ("WPN_ACTION_COMPLETE" or "WPN_IDLE_COMPLETE") ) continue;
					var name = path[prefix.Length..];
					if ( name.StartsWith( "Actions/SM/" ) ) name = name["Actions/SM/".Length..];
					var state = name.Split( '/' )[0];
					if ( state == "Attack" && Name( i ) is "Charge" or "Throw" ) state = Name( i );
					remaining.TryAdd( root == "Inspect" ? root : state, Convert.ToSingle( ev["m_flTimeValueSeconds"] ) );
				}
			}

			if ( path != root && path is not ("actions/Actions/SM" or "actions/Attack/SM" or "actions/Actions/SM/Reload/SM" or "actions/Idle/SM")
				&& !(belt && path is "actions/Actions/m249_negev_settle" or "HideBullets") ) continue;
			foreach ( var state in node.Items( "m_stateDefinitions" ).OfType<KV>() )
			{
				var from = Name( Index( state, "m_nStateNodeIdx" ) );
				foreach ( var route in state.Items( "m_transitionDefinitions" ).OfType<KV>() )
				{
					var transition = Node( Index( route, "m_nTransitionNodeIdx" ) );
					var to = Name( Index( transition, "m_nTargetStateNodeIdx" ) );
					if ( from is null || to is null || from == "Actions" ) continue;
					// A held inspect jumps to a sync marker. A fresh press blends from the current pose.
					if ( path == "Inspect" && Index( transition, "m_targetSyncIDNodeIdx" ) >= 0 ) continue;
					var duration = Convert.ToSingle( transition["m_flDuration"] );
					if ( path == "HideBullets" )
					{
						if ( to == "Off" ) BeltFade = duration;
						continue;
					}
					var change = Node( Index( transition, "m_nDurationOverrideNodeIdx" ) );
					if ( change is not null ) duration = Override( change, from );
					Enum.TryParse<GraphBuilder.Easing>( transition.GetValueOrDefault( "m_blendWeightEasing" ) as string, out var easing );
					if ( from == "Deploying" && to == "Inspect" )
						to = InspectMarker( Node( Index( route, "m_nConditionNodeIdx" ) ) ) ?? to;
					routes.TryAdd( (from, to), new( duration, easing ) );
				}
			}
		}

		// Only positive event conditions select a special inspect. The fallback negates both.
		string InspectMarker( KV condition )
		{
			for ( int depth = 0; depth < nodes.Length && condition is not null; depth++ )
			{
				if ( condition.Items( "m_eventIDs" ).FirstOrDefault() is string id && id is InspectDraw or InspectFix ) return id;
				if ( condition.GetValueOrDefault( "_class" ) as string != "CNmAndNode::CDefinition" ||
					condition.Items( "m_conditionNodeIndices" ).LastOrDefault() is not { } last ) break;
				condition = Node( Convert.ToInt32( last ) );
			}
			return null;
		}

		// Inspect switches on idle/deploy events. The CZ checks both, using a nested switch.
		float Override( KV change, string from, bool nested = false )
		{
			var condition = Node( Index( change, "m_nSwitchValueNodeIdx" ) );
			var id = condition.Items( "m_conditions" ).OfType<KV>().FirstOrDefault()?.GetValueOrDefault( "m_eventID" ) as string;
			var match = id == "WPN_STATE_IDLE" ? from == "Idle" : id == "WPN_STATE_DEPLOY" && from == "Deploying";
			var value = Node( Index( change, match ? "m_nTrueValueNodeIdx" : "m_nFalseValueNodeIdx" ) );
			if ( !nested && value?.ContainsKey( "m_nSwitchValueNodeIdx" ) == true ) return Override( value, from, true );
			return Convert.ToSingle( value?.GetValueOrDefault( "m_flValue" ) ?? change[match ? "m_flTrueValue" : "m_flFalseValue"] );
		}
	}
}
