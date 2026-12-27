using System;
using System.Linq;

namespace CrueltySquad;

/// <summary>
/// The game's water makes no sound going in or out (Water.gd only tells bodies they're in it). The sandbox game puts its
/// WaterVolume on every collider tagged "water" once a scene has loaded, which splashes as you get in and out; this finds
/// it on the same object and takes its enter and exit sounds away, keeping the rest (floating, the underwater muffle).
/// </summary>
public sealed partial class CrueltySquadQuietWater : Component
{
	static readonly string[] Sounds = ["SoundEnter", "SoundExit"];

	/// <summary>All the levels' water there is, for telling what's in it.</summary>
	internal static readonly List<CrueltySquadQuietWater> All = [];

	protected override void OnEnabled() => All.Add( this );

	protected override void OnDisabled() => All.Remove( this );

	/// <summary>Whether a point is in this water.</summary>
	public bool Contains( Vector3 position ) => GetComponent<BoxCollider>() is { } box
		&& BBox.FromPositionAndSize( WorldPosition + box.Center, box.Scale ).Contains( position );

	bool _done;
	TimeSince _since;

	protected override void OnStart() => _since = 0;

	protected override void OnUpdate()
	{
		if ( _done )
			return;

		foreach ( var component in GameObject.Components.GetAll<Component>() )
		{
			if ( component == this || component.GetType().Name != "WaterVolume" )
				continue;

			var type = TypeLibrary.GetType( component.GetType() );
			foreach ( var name in Sounds )
			{
				var property = type?.Properties.FirstOrDefault( p => p.Name == name );
				try
				{
					property?.SetValue( component, null );
				}
				catch ( Exception e )
				{
					Log.Warning( $"Cruelty Squad: couldn't quieten the water's {name}: {e.Message}" );
				}
			}
			_done = true;
			return;
		}

		// Not in a game that adds one: nothing to do.
		if ( _since > 5 )
			_done = true;
	}
}
