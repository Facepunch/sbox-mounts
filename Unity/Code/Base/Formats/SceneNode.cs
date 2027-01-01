using System.Numerics;

namespace Unity;

internal readonly record struct BodyData( float Mass, float LinearDamping, float AngularDamping );

/// <summary>Follow transform references within a single hierarchy. A prop never needs the rest of its level.</summary>
internal sealed class SceneNode
{
	public ObjectRef Object { get; }
	public string Name { get; }
	public int Layer { get; }
	public bool IsActive { get; }
	public ObjectRef[] Components { get; }
	public SceneNode Parent { get; }

	public BodyData? Body { get; }

	// Only a non-kinematic body splits a prop from its parent.
	public BodyData? DynamicBody { get; }
	public SceneNode[] Children => field ??= ReadChildren();
	Matrix4x4? world;
	public Matrix4x4 World => world ??= Parent is null ? Local : Local * Parent.World;
	Matrix4x4? local;
	public Matrix4x4 Local => local ??= ReadLocal();

	public SceneNode( ObjectRef obj, SceneNode parent = null )
	{
		Object = obj;
		Parent = parent;
		var reader = obj.Open();
		Components = reader.References();
		Layer = reader.Int32();
		Name = reader.String();
		reader.Skip( 2 );
		IsActive = reader.Bool();
		if ( Component( ClassId.Rigidbody ) is { IsNull: false } body )
		{
			var physics = body.Open();
			physics.Skip( 12 ); // owner
			Body = new BodyData( physics.Single(), physics.Single(), physics.Single() );
			if ( body.File.Fields.HasLayerOverrides( ClassId.Rigidbody ) )
				physics.Skip( 40 + 8 + 2 ); // centre of mass, inertia, layers and automatic calculation flags
			physics.Skip( 1 ); // gravity
			if ( !physics.Bool() ) DynamicBody = Body;
		}
	}

	/// <summary>A prefab's root as the game instantiates it: at a position and rotation, keeping only its own scale.</summary>
	public SceneNode( ObjectRef obj, Vector3 position, Rotation rotation ) : this( obj )
	{
		Local.TryDecompose( out var own );
		var world = Matrix4x4.CreateScale( own.Scale.x, own.Scale.y, own.Scale.z )
			* Matrix4x4.CreateFromQuaternion( new( rotation.x, rotation.y, rotation.z, rotation.w ) );
		world.Translation = new( position.x, position.y, position.z );
		this.world = world;
	}

	Matrix4x4 ReadLocal()
	{
		var reader = Components[0].Open();
		reader.Skip( 12 );
		var rotation = reader.Quaternion();
		var position = reader.Vector3();
		var scale = reader.Vector3();
		// A user interface object's saved position is only kept up to date in depth. Across, it's placed by its anchors in its parent's box.
		if ( Rect() is { } rect )
		{
			var parent = Parent?.Rect();
			var size = parent?.Size ?? Vector2.Zero;
			var anchor = rect.AnchorMin + (rect.AnchorMax - rect.AnchorMin) * rect.Pivot;
			var across = rect.Position + (anchor - (parent?.Pivot ?? Vector2.Zero)) * size;
			position = new Vector3( across.x, across.y, position.z );
		}
		return Space.Matrix( position, rotation, scale );
	}

	record struct RectData( Vector2 AnchorMin, Vector2 AnchorMax, Vector2 Position, Vector2 Size, Vector2 Pivot );
	RectData? rect;
	bool rectRead;

	RectData? Rect()
	{
		if ( rectRead ) return rect;
		rectRead = true;
		if ( Components.Length == 0 || Components[0].Class != ClassId.RectTransform ) return null;
		var reader = Components[0].Open();
		reader.Skip( 52 );
		reader.SkipArray( 12 ); // children
		reader.Reference(); // parent
		var min = reader.Vector2();
		var max = reader.Vector2();
		var position = reader.Vector2();
		var delta = reader.Vector2();
		var pivot = reader.Vector2();
		// Stretched anchors make the box a share of the parent's, grown by the size difference.
		var size = delta + (max - min) * (Parent?.Rect()?.Size ?? Vector2.Zero);
		return rect = new( min, max, position, size, pivot );
	}

	/// <summary>A user interface object's box: its size, and where in it (0 to 1 across) its position is. Null for other objects.</summary>
	public (Vector2 Size, Vector2 Pivot)? Box() => Rect() is { } r ? (r.Size, r.Pivot) : null;

	SceneNode[] ReadChildren()
	{
		var reader = Components[0].Open();
		reader.Skip( 52 );
		var children = new SceneNode[reader.Count( 12 )];
		for ( int i = 0; i < children.Length; i++ )
			children[i] = new( reader.Reference().Open().Reference(), this );
		return children;
	}

	// A model selected inside a level inherits its parents' scale and name context.
	public static SceneNode Read( ObjectRef obj )
	{
		var reader = obj.Open();
		reader.Skip( 4 );
		return ReadTransform( reader.Reference() );
	}

	/// <summary>The object a transform belongs to, with its parents, as a skinned mesh's bones refer to them.</summary>
	public static SceneNode FromTransform( ObjectRef transform ) => ReadTransform( transform );

	static SceneNode ReadTransform( ObjectRef transform )
	{
		var reader = transform.Open();
		var obj = reader.Reference();
		reader.Skip( 40 );
		reader.SkipArray( 12 );
		var parent = reader.Reference();
		return new( obj, parent.IsNull ? null : ReadTransform( parent ) );
	}

	public static IEnumerable<SceneNode> Roots( SerializedFile file )
	{
		foreach ( var transform in file.All( ClassId.Transform ) )
		{
			var reader = transform.Open();
			var obj = reader.Reference();
			reader.Skip( 40 );
			reader.SkipArray( 12 );
			if ( reader.Reference().IsNull && !obj.IsNull ) yield return new( obj );
		}
	}

	public Matrix4x4 RelativeTo( SceneNode ancestor )
	{
		var matrix = Matrix4x4.Identity;
		for ( var node = this; node != ancestor; node = node.Parent ) matrix *= node.Local;
		return matrix;
	}

	// A prefab can wrap the character. Its first animator owns the skeleton.
	public IEnumerable<SceneNode> Rig() => Active( singleRig: !Component( ClassId.Animator ).IsNull );

	public IEnumerable<SceneNode> Active( bool singleRig = false )
	{
		yield return this;
		foreach ( var child in Children )
		{
			if ( !child.IsActive ) continue;
			// A held item can have its own skeleton and animation controller.
			if ( singleRig && child.Component( ClassId.Animator ) is { IsNull: false } animator && !AnimatorData.Read( animator ).Avatar.IsNull ) continue;
			foreach ( var node in child.Active( singleRig ) ) yield return node;
		}
	}

	public ObjectRef Component( ClassId type )
	{
		foreach ( var c in Components )
			if ( c.Class == type ) return c;
		return default;
	}

	public override string ToString() => Parent is null ? Name : $"{Parent}/{Name}";
}
