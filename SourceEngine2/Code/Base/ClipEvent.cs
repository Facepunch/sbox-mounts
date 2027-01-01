using Sandbox;
using Sandbox.Animation;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

/// <summary>An event authored in a mounted Source 2 animation, including game-specific fields.</summary>
sealed class ClipEvent : AnimationEvent
{
	/// <summary>The authored event name or event class.</summary>
	public string Name { get; init; }

	/// <summary>The matching synchronization marker, when this event is on the clip's sync track.</summary>
	public string SyncId { get; init; }

	/// <summary>Legacy event options, when present.</summary>
	public string Options { get; init; }

	/// <summary>Original event fields, including game-specific parameters.</summary>
	public IReadOnlyDictionary<string, object> Fields { get; init; }

	// The graph reads typed events. IAnimationEvent and Clip.GetEvents read the original
	// payload as well, even for game-specific types without a graph equivalent.
	internal static void Import( KV data )
	{
		var events = data.Items( "m_events" );
		if ( events.Length == 0 ) return;

		var sync = (data.GetValueOrDefault( "m_syncTrack" ) as KV).Items( "m_syncEvents" );
		var result = new List<object>( events.Length );
		foreach ( var item in events )
		{
			if ( item is not KV entry || entry.GetValueOrDefault( "_class" ) is not string type || !type.StartsWith( "CNm", StringComparison.Ordinal ) )
			{
				result.Add( item );
				continue;
			}

			float Time( string key ) => entry.GetValueOrDefault( key ) is KV time ? Convert.ToSingle( time.GetValueOrDefault( "m_flValue" ) ) : 0;
			var start = Math.Clamp( Time( "m_flStartTime" ), 0, 1 );
			var duration = Math.Clamp( Time( "m_flDuration" ), 0, 1 - start );
			// Managed range events dispatch on every sampled frame. Creation cues fire once,
			// while the original duration remains available in Fields for playback.
			var cue = type is "CNmSoundEvent" or "CNmParticleEvent";
			if ( cue ) duration = 0;
			var name = type == "CNmLegacyEvent" ? entry.GetValueOrDefault( "m_animEventClassName" ) as string : type;
			var id = entry.GetValueOrDefault( "m_syncID" ) as string;
			var marker = !string.IsNullOrEmpty( id ) && sync.Any( x => x is KV item && item.GetValueOrDefault( "m_ID" ) as string == id );
			var json = Json.Serialize( new ClipEvent { Name = name ?? type, Fields = entry, SyncId = marker ? id : null } );

			if ( ConvertGraphEvent( entry, type ) )
			{
				entry["m_startTime"] = start;
				entry["m_duration"] = duration;
				result.Add( entry );
			}

			result.Add( new KV
			{
				["_class"] = "CGenericEvent",
				["m_name"] = "AE_MANAGED_EVENT",
				// One-shot cues belong to their clip even before it becomes the dominant pose.
				["m_fireDuringTransitions"] = cue,
				["m_startTime"] = start,
				["m_duration"] = duration,
				["m_eventData"] = new KV { ["Type"] = typeof( ClipEvent ).FullName, ["Data"] = json }
			} );
		}
		data["m_events"] = result.ToArray();
	}

	static bool ConvertGraphEvent( KV entry, string type )
	{
		switch ( type )
		{
			case "CNmIDEvent":
			case "CNmOrientationWarpEvent":
				break;
			case "CNmFootEvent":
				entry["m_phase"] = entry.GetValueOrDefault( "m_phase" ) switch
				{
					"LeftFootDown" => 0,
					"RightFootPassing" => 1,
					"RightFootDown" => 2,
					"LeftFootPassing" => 3,
					_ => 4
				};
				break;
			case "CNmTransitionEvent":
				entry["m_optionalMarkerID"] = entry.GetValueOrDefault( "m_ID" );
				entry["m_rule"] = entry.GetValueOrDefault( "m_rule" ) switch
				{
					"BlockTransition" => 2,
					"ConditionallyAllowTransition" => 1,
					_ => 0
				};
				break;
			case "CNmFloatCurveEvent":
				if ( entry.GetValueOrDefault( "m_curve" ) is not KV curve || !curve.ContainsKey( "m_spline" ) ) return false;
				curve["m_points"] = curve.Items( "m_spline" ).OfType<KV>().Select( src => new KV
				{
					["m_parameter"] = Convert.ToSingle( src.GetValueOrDefault( "x" ) ),
					["m_value"] = Convert.ToSingle( src.GetValueOrDefault( "y" ) ),
					["m_inTangent"] = Convert.ToSingle( src.GetValueOrDefault( "m_flSlopeIncoming" ) ),
					["m_outTangent"] = Convert.ToSingle( src.GetValueOrDefault( "m_flSlopeOutgoing" ) )
				} ).ToArray();
				break;
			default:
				return false;
		}
		entry["_class"] = "C" + type[3..];
		return true;
	}
}
