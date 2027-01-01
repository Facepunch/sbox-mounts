using System;

namespace Source1.Vtmb;

/// <summary>
/// Hides the map's other sealed regions from each camera, as Bloodlines' PVS did: la_hub_1's sewer sits over the street
/// behind sky faces, which are not drawn. Objects of a region carry <see cref="Tag"/>; every frame each camera excludes
/// the tags of the regions it is not in, and the 3D skybox (<see cref="SkyboxTag"/>) while it is in a region that sees no
/// sky. Where the camera's leaf belongs to no region (inside a wall, outside the map), it keeps the last region it was
/// in, so clipping into a wall shows no flash. A camera that has not been in any region yet sees everything.
/// <para>
/// Objects that move (NPCs, physics props) carry <see cref="MobileTag"/> instead, and their region tag follows where
/// they are. New ones are found by a scan every <see cref="MobileScanInterval"/> seconds.
/// </para>
/// </summary>
[Hide]
public sealed class SourceRegionMap : Component
{
	[ConVar( "vtmb_show_full_map", Help = "Draw every Bloodlines map region and its 3D skybox from any camera position." )]
	public static bool ShowFullMap { get; set; }

	public const string TagPrefix = "source1_region_";
	public const string MobileTag = "source1_region_mobile";
	public const string SkyboxTag = "source1_skybox3d";
	private const float MobileScanInterval = 0.5f;

	public struct Node
	{
		public Vector4 Plane { get; set; }
		public int Front { get; set; }
		public int Back { get; set; }
	}

	[Property] public List<Node> Nodes { get; set; } = [];
	[Property] public int Root { get; set; } = -1;
	[Property] public List<int> Regions { get; set; } = [];
	/// <summary>The regions that see a sky face, and so the 3D skybox.</summary>
	[Property] public List<int> SkyRegions { get; set; } = [];

	readonly Dictionary<CameraComponent, int> _cameraRegions = [];
	readonly List<CameraComponent> _cameras = [];
	readonly Dictionary<GameObject, int> _mobile = [];
	readonly List<GameObject> _removed = [];
	RealTimeSince _sinceMobileScan = MobileScanInterval;

	public static string Tag( int region ) => region >= 0 ? $"{TagPrefix}{region}" : null;

	/// <summary>The region at a world position, or -1 for none (solid, outside the map, the 3D skybox area).</summary>
	public int FindRegion( Vector3 position )
	{
		position = WorldTransform.PointToLocal( position );
		int index = Root;
		for ( int remaining = Nodes.Count + 1; index >= 0; remaining-- )
		{
			if ( remaining == 0 || index >= Nodes.Count )
				throw new InvalidOperationException( "Invalid Source region BSP tree." );
			var node = Nodes[index];
			var distance = position.x * node.Plane.x + position.y * node.Plane.y + position.z * node.Plane.z - node.Plane.w;
			index = distance >= 0 ? node.Front : node.Back;
		}
		return -index - 2;
	}

	/// <summary>The region <paramref name="camera"/> is in, or the last one it was in, or -1 if it has been in none.</summary>
	public int CameraRegion( CameraComponent camera )
	{
		var region = FindRegion( camera.WorldPosition );
		if ( region >= 0 )
			_cameraRegions[camera] = region;
		else
			region = _cameraRegions.GetValueOrDefault( camera, -1 );
		return region;
	}

	/// <summary>Whether a camera in <paramref name="region"/> draws the 3D skybox.</summary>
	public bool SeesSky( int region ) => region < 0 || SkyRegions.Contains( region );

	/// <summary>Adds what a camera in <paramref name="region"/> leaves out to <paramref name="tags"/>.</summary>
	public void ExcludeOthers( int region, TagSet tags )
	{
		if ( region < 0 )
			return;
		foreach ( var other in Regions )
			if ( other != region )
				tags.Add( Tag( other ) );
		if ( !SeesSky( region ) )
			tags.Add( SkyboxTag );
	}

	protected override void OnPreRender()
	{
		if ( Regions.Count == 0 )
			return;
		UpdateMobile();
		var showFullMap = ShowFullMap;
		_cameras.Clear();
		Scene.GetAll( _cameras );
		foreach ( var camera in _cameras )
		{
			if ( (camera.GameObject.Flags & GameObjectFlags.EditorOnly) != 0 )
				continue;
			var region = CameraRegion( camera );
			if ( showFullMap )
				region = -1;
			foreach ( var other in Regions )
				SetExcluded( camera, Tag( other ), region >= 0 && other != region );
			SetExcluded( camera, SkyboxTag, !SeesSky( region ) );
		}
		_cameras.Clear();
	}

	static void SetExcluded( CameraComponent camera, string tag, bool excluded )
	{
		if ( !excluded )
			camera.RenderExcludeTags.Remove( tag );
		else if ( !camera.RenderExcludeTags.Has( tag ) )
			camera.RenderExcludeTags.Add( tag );
	}

	/// <summary>Moves each mobile object's region tag to the region it is in now. Out of every region, it keeps the last one.</summary>
	void UpdateMobile()
	{
		if ( _sinceMobileScan >= MobileScanInterval )
		{
			_sinceMobileScan = 0;
			foreach ( var gameObject in Scene.GetAllObjects( true ) )
				if ( gameObject.Tags.Has( MobileTag, false ) )
					_mobile.TryAdd( gameObject, -1 );
		}

		foreach ( var (gameObject, current) in _mobile )
		{
			if ( !gameObject.IsValid() )
			{
				_removed.Add( gameObject );
				continue;
			}
			var region = FindRegion( gameObject.WorldPosition );
			if ( region < 0 || region == current )
				continue;
			if ( current >= 0 )
				gameObject.Tags.Remove( Tag( current ) );
			gameObject.Tags.Add( Tag( region ) );
			_removed.Add( gameObject );
		}

		// Region changes are written back after the loop; destroyed objects are dropped.
		foreach ( var gameObject in _removed )
		{
			if ( gameObject.IsValid() )
				_mobile[gameObject] = FindRegion( gameObject.WorldPosition );
			else
				_mobile.Remove( gameObject );
		}
		_removed.Clear();
	}

	protected override void OnDisabled()
	{
		foreach ( var camera in _cameraRegions.Keys )
		{
			if ( !camera.IsValid() )
				continue;
			foreach ( var other in Regions )
				camera.RenderExcludeTags.Remove( Tag( other ) );
			camera.RenderExcludeTags.Remove( SkyboxTag );
		}
		_cameraRegions.Clear();
		_cameras.Clear();
	}
}
