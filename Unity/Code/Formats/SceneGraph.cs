using System.Numerics;

namespace Unity;

/// <summary>A game object and its place in the hierarchy.</summary>
internal sealed class SceneNode
{
	public ObjectRef Object { get; init; }
	public string Name { get; init; }
	public int Layer { get; init; }
	public bool IsActive { get; init; }
	public ObjectRef[] Components { get; init; }
	public SceneNode Parent { get; set; }
	public List<SceneNode> Children { get; } = [];

	/// <summary>Relative to the parent, in s&amp;box space.</summary>
	public Matrix4x4 Local { get; init; }

	public Matrix4x4 World => Parent is null ? Local : Local * Parent.World;

	public Matrix4x4 RelativeTo( SceneNode ancestor )
	{
		var matrix = Matrix4x4.Identity;
		for ( var node = this; node != ancestor; node = node.Parent ) matrix *= node.Local;
		return matrix;
	}

	/// <summary>This node and everything below it. Inactive children are left out with all of theirs.</summary>
	public IEnumerable<SceneNode> Active()
	{
		yield return this;
		foreach ( var child in Children )
			if ( child.IsActive )
				foreach ( var node in child.Active() ) yield return node;
	}

	public ObjectRef Component( ClassId type ) => Components.FirstOrDefault( c => c.Class == type );

	public override string ToString() => Parent is null ? Name : $"{Parent}/{Name}";
}

/// <summary>The hierarchy of all game objects in a file: either a scene, or the prefabs among other assets.</summary>
internal sealed class SceneGraph
{
	public List<SceneNode> Roots { get; } = [];

	/// <summary>Nodes by the id of their transform, and by the id of their game object.</summary>
	readonly Dictionary<long, SceneNode> byTransform = [];
	readonly Dictionary<long, SceneNode> byObject = [];

	public SceneGraph( SerializedFile file )
	{
		var parents = new List<(SceneNode Node, long Parent)>();
		foreach ( var transform in file.All( ClassId.Transform ).Concat( file.All( ClassId.RectTransform ) ) )
		{
			var reader = transform.Open();
			var gameObject = reader.Reference();
			var rotation = reader.Quaternion();
			var position = reader.Vector3();
			var scale = reader.Vector3();
			reader.Skip( reader.Count( 12 ) * 12 ); // children
			var parent = reader.Reference();
			if ( gameObject.IsNull ) continue;

			reader = gameObject.Open();
			var components = reader.Array( reader.Reference );
			int layer = reader.Int32();
			var name = reader.String();
			reader.Skip( 2 ); // tag
			var node = new SceneNode
			{
				Object = gameObject,
				Components = components,
				Layer = layer,
				Name = name,
				IsActive = reader.Bool(),
				Local = Space.Matrix( position, rotation, scale )
			};
			byTransform[transform.Id] = node;
			byObject[gameObject.Id] = node;
			parents.Add( (node, parent.Id) );
		}

		foreach ( var (node, parent) in parents )
		{
			if ( byTransform.TryGetValue( parent, out var parentNode ) )
			{
				node.Parent = parentNode;
				parentNode.Children.Add( node );
			}
			else
				Roots.Add( node );
		}
	}

	public SceneNode FromTransform( ObjectRef transform ) => byTransform.GetValueOrDefault( transform.Id );

	public SceneNode FromObject( ObjectRef gameObject ) => byObject.GetValueOrDefault( gameObject.Id );

	/// <summary>The node that a component belongs to. All components start with a reference to their object.</summary>
	public SceneNode FromComponent( ObjectRef component ) => byObject.GetValueOrDefault( component.Open().Reference().Id );
}
