using System;

namespace FromSoftware;

/// <summary>
/// Makes things splash, float and swim in the game's water. That is the engine's own water, without its surface: what is seen is
/// the water of the map. It only works while someone is near, as maps have many waters.
/// </summary>
[Hide]
public sealed class MapWater : Component
{
	/// <summary>How deep to look for the ground, how deep water is where there is none, and how many places along each side are measured.</summary>
	const float Deepest = 1000, UnknownDepth = 200;
	const int Places = 5;

	/// <summary>Ground that is this much deeper than the rest is no bottom of the water, but a room below it.</summary>
	const float Drop = 100;

	/// <summary>How close someone has to be, and how often that is looked at, in seconds.</summary>
	const float Reach = 2500, Pause = 0.5f;

	[Property] public Vector2 Size { get; set; }

	WaterBody water;
	TimeUntil nextLook;

	protected override void OnStart()
	{
		// Every player makes their own, or those who join would get the host's as well
		water = new GameObject( GameObject, true, "effects" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved }.AddComponent<WaterBody>( false );
		(water.Size, water.Depth, water.Underwater) = (Size, FindDepth(), false);

		// Not all in the same frame
		nextLook = Random.Shared.Float( 0, Pause );
	}

	protected override void OnUpdate()
	{
		if ( nextLook > 0 || !water.IsValid() ) return;
		nextLook = Pause;
		var isNear = Scene.GetAll<PlayerController>().Any( IsNear );
		if ( isNear == water.Enabled ) return;
		water.Enabled = isNear;
		if ( !isNear ) return;

		foreach ( var child in water.GameObject.Children )
			if ( child.Tags.Has( WaterBody.SurfaceTag ) && child.GetComponent<ModelRenderer>( true ) is { } surface ) surface.Enabled = false;
	}

	bool IsNear( PlayerController player )
	{
		var place = WorldTransform.PointToLocal( player.WorldPosition );
		return new BBox( new Vector3( Size * -0.5f, 0 ), new Vector3( Size * 0.5f, 0 ) ).ClosestPoint( place ).Distance( place ) < Reach;
	}

	/// <summary>Deeper than most of the ground, but not into the rooms below the water.</summary>
	float FindDepth()
	{
		var depths = new List<float>();
		for ( var i = 0; i < Places * Places; i++ )
		{
			var place = WorldTransform.PointToWorld( new Vector3( ((i % Places + 0.5f) / Places - 0.5f) * Size.x, ((i / Places + 0.5f) / Places - 0.5f) * Size.y, 0 ) );
			var ground = Scene.Trace.Ray( place, place + Vector3.Down * Deepest ).WithoutTags( "player", "trigger" ).IgnoreDynamic().Run();
			if ( ground.Hit && !ground.StartedSolid ) depths.Add( ground.Distance );
		}

		depths.Sort();
		for ( var i = Math.Max( 1, depths.Count / 5 ); i < depths.Count; i++ )
			if ( depths[i] - depths[i - 1] > Drop ) return depths[i - 1];
		return depths.Count > 0 ? depths[depths.Count * 3 / 4] : UnknownDepth;
	}
}
