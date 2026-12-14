using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

sealed class ParticleLoader( Content content, string file ) : ResourceLoader
{
	PrefabFile prefab;

	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes ) return null;
		var name = file[..^2];
		var data = CompiledResource.Read( bytes ).ReadData();
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			var dependencies = new Dictionary<string, KV>( StringComparer.OrdinalIgnoreCase ) { [name] = data };
			Build( name, data, null, 0, dependencies, new( StringComparer.OrdinalIgnoreCase ) );
		}
		return prefab = builder.Create();
	}

	// Expand children while converting. Neither the prefab nor its components retain the source data.
	void Build( string name, KV data, ParticleConverter parent, float delay, Dictionary<string, KV> dependencies, HashSet<string> ancestors )
	{
		ancestors.Add( name );
		var root = new GameObject( false, System.IO.Path.GetFileNameWithoutExtension( name ) );
		if ( parent is not null )
		{
			root.Parent = parent.Root;
			root.LocalTransform = global::Transform.Zero;
		}

		var converter = new ParticleConverter( data, content, parent, root );
		converter.Configure( delay );
		foreach ( var child in data.Entries( "m_Children" ) )
		{
			if ( child.Flag( "m_bDisableChild" ) || child.Flag( "m_bEndCap" ) ) continue;
			var path = child.Text( "m_ChildRef" );
			if ( string.IsNullOrEmpty( path ) || ancestors.Contains( path ) ) continue;
			if ( !dependencies.TryGetValue( path, out var definition ) )
			{
				if ( content.ReadDependency( path ) is not { } bytes ) continue;
				dependencies.Add( path, definition = CompiledResource.Read( bytes ).ReadData() );
			}
			Build( path, definition, converter, delay + child.Number( "m_flDelay" ), dependencies, ancestors );
		}
		root.Enabled = true;
		ancestors.Remove( name );
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
	}
}
