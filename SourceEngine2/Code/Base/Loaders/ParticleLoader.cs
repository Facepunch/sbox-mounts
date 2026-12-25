using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

sealed class ParticleLoader( Content content, string file, bool impact = false, string config = null ) : ResourceLoader
{
	PrefabFile prefab;

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.PrefabFile;
		if ( impact || config is not null ) return null;
		if ( name == "impact.prefab" ) return new ParticleLoader( content, file, true );
		return name.StartsWith( "config_" ) && name.EndsWith( ".prefab" ) && name.Length > 14
			? new ParticleLoader( content, file, config: name[7..^7] )
			: null;
	}

	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes ) return null;
		var name = file[..^2];
		var data = CompiledResource.Read( bytes ).ReadData();
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			var dependencies = new Dictionary<string, KV>( StringComparer.OrdinalIgnoreCase ) { [name] = data };
			Build( name, data, null, 0, dependencies, new( StringComparer.OrdinalIgnoreCase ) ).Enabled = true;
		}
		return prefab = builder.Create();
	}

	// Expand children while converting. Neither the prefab nor its components retain the source data.
	GameObject Build( string name, KV data, ParticleConverter parent, float delay, Dictionary<string, KV> dependencies, HashSet<string> ancestors )
	{
		ancestors.Add( name );
		var root = new GameObject( false, System.IO.Path.GetFileNameWithoutExtension( name ) );
		if ( parent is null && impact )
		{
			// Source impact particles use Z for the surface normal. BulletImpact faces into the hit.
			var hit = new GameObject( false, "Impact" );
			hit.AddComponent<TemporaryEffect>();
			root.SetParent( hit, false );
			root.LocalRotation = Rotation.FromPitch( -90 );
			hit.Enabled = true;
		}
		else if ( parent is not null )
		{
			root.Parent = parent.Root;
			root.LocalTransform = global::Transform.Zero;
		}

		var converter = new ParticleConverter( data, content, parent, root );
		if ( parent is null && config is not null ) converter.ConfigureInputs( config );
		converter.Configure( delay );

		Dictionary<int, ParticleChoice> choices = null;
		foreach ( var op in data.Entries( "m_PreEmissionOperators" ) )
		{
			if ( op.Text( "_class" ) != "C_OP_ChooseRandomChildrenInGroup" || !op.Flag( "m_bRunOnce" ) ) continue;
			var choice = root.AddComponent<ParticleChoice>();
			choice.Count = op.Index( "m_flNumberOfChildren", 1 );
			choices ??= [];
			choices[op.Index( "m_nChildGroupID", 1 )] = choice;
		}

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
			var effect = Build( path, definition, converter, delay + child.Number( "m_flDelay" ), dependencies, ancestors );
			if ( choices is not null && choices.TryGetValue( definition.Index( "m_nGroupID" ), out var group ) )
				group.Options.Add( effect );
			else
				effect.Enabled = true;
		}
		ancestors.Remove( name );
		return root;
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
	}
}
