using System.Globalization;
using System.Numerics;
using System.Text;

namespace Unity;

/// <summary>A game object that makes a model, with the renderers and colliders that are part of it.</summary>
internal sealed class ModelSource
{
	/// <summary>Prefabs with more renderers than this are pieces of a level.</summary>
	const int LargestPrefab = 100;
	const int LargestProp = 20;

	public readonly record struct Part( SceneNode Node, RendererData Renderer, ObjectRef Mesh );

	public SceneNode Root { get; }
	public bool IsCharacter { get; }

	/// <summary>How large the root object is in the world. Its parts are relative to it without this.</summary>
	public Vector3 Scale { get; }
	public List<Part> Parts { get; } = [];
	public List<(SceneNode Node, ColliderData Shape)> Shapes { get; } = [];
	public RigidbodyData? Body { get; }

	public ModelSource( GameMount mount, SceneNode root, bool ownMeshOnly = false )
	{
		Root = root;
		IsCharacter = IsAnimated( root );
		Body = BodyOf( root );
		root.World.TryDecompose( out var transform );
		Scale = Size( transform.Scale );

		foreach ( var node in ownMeshOnly ? [root] : IsCharacter ? root.Active() : Attached( root ) )
		{
			Parts.AddRange( PartsOf( mount, node ).Where( p => !p.Renderer.IsBatched ) );
			if ( mount.IsPassable( node.Layer ) ) continue;
			foreach ( var component in node.Components )
				if ( ColliderData.Is( component.Class ) && new ColliderData( component ) is { IsSolid: true } shape ) Shapes.Add( (node, shape) );
		}

		// Renderers in a group's lower levels of detail are the same objects again.
		var lower = LowerLods( root );
		Parts.RemoveAll( p => lower.Contains( p.Renderer.Self ) );
	}

	static Vector3 Size( Vector3 scale )
	{
		static float Axis( float s ) => Math.Abs( s ) < 1e-4f ? 1 : Math.Abs( s );
		return new( Axis( scale.x ), Axis( scale.y ), Axis( scale.z ) );
	}

	/// <summary>The same for objects that look and collide the same.</summary>
	public string Key
	{
		get
		{
			var key = new StringBuilder( IsCharacter ? "character" : Body is null ? "static" : "body" );
			void Reference( ObjectRef asset ) => key.Append( '|' ).Append( asset.File?.Name ).Append( asset.Id );
			void Place( SceneNode node )
			{
				var m = node.RelativeTo( Root );
				Span<float> values = [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.M41, m.M42, m.M43];
				foreach ( float value in values ) key.Append( CultureInfo.InvariantCulture, $",{value + 0.0f:0.##}" );
			}

			if ( Root.Component( ClassId.Animator ) is { IsNull: false } animator && IsCharacter ) Reference( AnimatorData.Read( animator ).Controller );
			foreach ( var part in Parts )
			{
				Reference( part.Mesh );
				foreach ( var material in part.Renderer.Materials ) Reference( material );
				Place( part.Node );
			}
			foreach ( var (node, shape) in Shapes )
			{
				Reference( shape.Mesh );
				key.Append( CultureInfo.InvariantCulture, $"{shape.Type}{shape.Center}{shape.Size}{shape.Radius}{shape.Height}" );
				Place( node );
			}
			return key.ToString();
		}
	}

	/// <summary>All objects below this one that make a model of their own.</summary>
	public static IEnumerable<ModelSource> Find( GameMount mount, SceneNode root, bool isPrefab )
	{
		if ( IsSeparate( root ) || isPrefab && Attached( root ).Sum( n => n.Components.Count( IsRenderer ) ) is > 0 and <= LargestPrefab )
		{
			var source = new ModelSource( mount, root );
			if ( source.Parts.Count > 0 ) yield return source;
			if ( source.IsCharacter ) yield break;
			foreach ( var part in root.Active() )
				if ( part != root && IsSeparate( part ) && Owner( part.Parent ) == Owner( root ) )
					foreach ( var model in Find( mount, part, false ) ) yield return model;
			yield break;
		}

		if ( HasOwnMesh( root ) )
		{
			var whole = new ModelSource( mount, root );
			bool isProp = whole.Parts.Count <= LargestProp;
			var source = isProp ? whole : new ModelSource( mount, root, true );
			if ( source.Parts.Count > 0 ) yield return source;
			if ( isProp )
			{
				foreach ( var part in root.Active() )
					if ( part != root && IsSeparate( part ) && Owner( part.Parent ) == Owner( root ) )
						foreach ( var model in Find( mount, part, false ) ) yield return model;
				yield break;
			}
		}

		foreach ( var child in root.Children )
			if ( child.IsActive )
				foreach ( var model in Find( mount, child, false ) ) yield return model;
	}

	/// <summary>Whether an object is drawn by itself, rather than only holding others or being baked into the level.</summary>
	static bool HasOwnMesh( SceneNode node )
	{
		if ( node.Component( ClassId.MeshRenderer ) is { IsNull: false } renderer ) return !new RendererData( renderer ).IsBatched;
		return node.Component( ClassId.LODGroup ) is { IsNull: false } group
			&& new LodGroupData( group ).Lods is [var first, ..]
			&& first.Renderers.Any( r => !r.IsNull && !new RendererData( r ).IsBatched );
	}

	/// <summary>The closest object above this one, or itself, that moves by itself.</summary>
	static SceneNode Owner( SceneNode node )
	{
		while ( node is not null && !IsSeparate( node ) ) node = node.Parent;
		return node;
	}

	/// <summary>Objects that move by themselves: characters and physics props.</summary>
	public static bool IsSeparate( SceneNode node ) => IsAnimated( node ) || BodyOf( node ) is not null;

	static bool IsRenderer( ObjectRef component ) => component.Class is ClassId.MeshRenderer or ClassId.SkinnedMeshRenderer;

	static RigidbodyData? BodyOf( SceneNode node ) =>
		node.Component( ClassId.Rigidbody ) is { IsNull: false } body && RigidbodyData.Read( body ) is { IsKinematic: false } data ? data : null;

	static bool IsAnimated( SceneNode node ) =>
		node.Component( ClassId.Animator ) is { IsNull: false } animator && !AnimatorData.Read( animator ).Avatar.IsNull
		&& node.Active().Any( n => !n.Component( ClassId.SkinnedMeshRenderer ).IsNull );

	/// <summary>This object and everything below it that doesn't move by itself.</summary>
	public static IEnumerable<SceneNode> Attached( SceneNode node )
	{
		yield return node;
		foreach ( var child in node.Children )
			if ( child.IsActive && !IsSeparate( child ) )
				foreach ( var part in Attached( child ) ) yield return part;
	}

	/// <summary>The enabled renderers on an object, with their meshes.</summary>
	public static IEnumerable<Part> PartsOf( GameMount mount, SceneNode node )
	{
		if ( mount.IsHidden( node.Layer ) ) yield break;
		foreach ( var component in node.Components )
		{
			if ( !IsRenderer( component ) ) continue;
			var renderer = new RendererData( component );
			if ( !renderer.IsEnabled || renderer.ShadowsOnly ) continue;
			if ( renderer.Materials.Any( m => !m.IsNull && mount.IsMarker( m.Name ) ) ) continue;
			var mesh = renderer.SkinnedMesh;
			if ( component.Class == ClassId.MeshRenderer && node.Component( ClassId.MeshFilter ) is { IsNull: false } filter )
			{
				var reader = filter.Open();
				reader.Reference();
				mesh = reader.Reference();
			}
			if ( !mesh.IsNull && mesh.Class == ClassId.Mesh ) yield return new( node, renderer, mesh );
		}
	}

	/// <summary>Renderers that only show from further away.</summary>
	public static HashSet<ObjectRef> LowerLods( SceneNode root )
	{
		var lower = new HashSet<ObjectRef>();
		foreach ( var node in root.Active() )
		{
			if ( node.Component( ClassId.LODGroup ) is not { IsNull: false } component ) continue;
			var group = new LodGroupData( component );
			if ( !group.IsEnabled ) continue;
			foreach ( var lod in group.Lods.Skip( 1 ) ) lower.UnionWith( lod.Renderers );
			if ( group.Lods.Length > 0 ) lower.ExceptWith( group.Lods[0].Renderers );
		}
		return lower;
	}
}
