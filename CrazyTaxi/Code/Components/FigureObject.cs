using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>One of the game's figures in a scene: its parts, the shadow under it, and the flat model that stands in from far off.</summary>
sealed class FigureObject
{
	readonly SceneWorld _world;
	readonly CrazyTaxiMount _mount;
	readonly int _stage;
	readonly List<(int Joint, uint Model)> _models;
	readonly uint _flatModel;
	readonly bool _hasBlob;
	/// <summary>Made when they're first shown: most of a city's people are only ever seen flat.</summary>
	List<(int Joint, SceneObject Object)> _parts;
	SceneObject _flat, _blob;

	public FigureObject( SceneWorld world, CrazyTaxiMount mount, int stage, List<(int Joint, uint Model)> parts, uint flat = 0, bool blob = true )
	{
		(_world, _mount, _stage, _models, _flatModel, _hasBlob) = (world, mount, stage, parts, flat, blob);
	}

	SceneObject Make( uint model ) => new( _world, _mount.LoadAt( model, _stage ) ) { RenderingEnabled = false };

	public void Delete()
	{
		foreach ( var (_, part) in _parts ?? [] ) part.Delete();
		_flat?.Delete();
		_blob?.Delete();
		(_parts, _flat, _blob) = (null, null, null);
	}

	void Enable( bool parts, bool flat )
	{
		if ( parts && _parts is null )
		{
			_parts = _models.Select( p => (p.Joint, Make( p.Model )) ).ToList();
			if ( _hasBlob ) _blob = Make( Figures.Blob );
		}
		if ( flat && _flat is null && _flatModel != 0 ) _flat = Make( _flatModel );
		foreach ( var (_, part) in _parts ?? [] ) part.RenderingEnabled = parts;
		if ( _blob is not null ) _blob.RenderingEnabled = parts;
		if ( _flat is not null ) _flat.RenderingEnabled = flat;
	}

	public void Hide() => Enable( false, false );

	/// <summary>In full: where the body is, how its joints are, and the way up of the ground.</summary>
	public void Show( Transform body, IReadOnlyList<Transform> pose, Vector3 up )
	{
		Enable( true, false );
		foreach ( var (joint, part) in _parts ) part.Transform = body.ToWorld( pose[joint] );
		if ( _blob is null ) return;
		var facing = body.Rotation.Forward;
		_blob.Transform = new Transform( body.Position, Rotation.LookAt( facing - up * Vector3.Dot( facing, up ), up ) );
	}

	/// <summary>Flat, turned to a viewer. Its front is -Z, as theirs is.</summary>
	public void ShowFlat( Vector3 at, Vector3 from )
	{
		Enable( false, true );
		if ( _flat is null ) return;
		var to = at - from;
		_flat.Transform = new Transform( Conv.Position( at ), Conv.ObjectRotation( (int)(MathF.Atan2( to.x, to.z ) * Units), 0 ) );
	}

	/// <summary>16-bit turns in a radian.</summary>
	public const float Units = 65536 / (2 * MathF.PI);

	public static Transform[] Engine( Figures.Pose[] pose ) => pose.Select( Engine ).ToArray();
	public static Transform Engine( Figures.Pose p ) => new( Conv.Position( p.At ), Rotation.LookAt( Conv.Direction( -p.Z ), Conv.Direction( p.Y ) ) );
	public static Transform[][] Engine( Figures.Pose[][] frames ) => frames.Select( Engine ).ToArray();
}
