using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Base;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.CounterStrike2;

sealed class DecalGroups( Content content ) : ResourceLoader
{
	internal const string File = "scripts/decalgroups.vdata";

	readonly Lazy<KV> groups = new( () => content.ReadDependency( File ) is { } bytes
		? new KV( CompiledResource.Read( bytes ).ReadData(), StringComparer.OrdinalIgnoreCase ) : [] );

	protected override object Load() => content.ReadDependency( File );

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.PrefabFile;
		return name.EndsWith( ".prefab" ) && groups.Value.GetValueOrDefault( name[..^7] ) is KV group
			? new DecalPrefab( content, group ) : null;
	}

	sealed class DecalPrefab( Content content, KV group ) : ResourceLoader
	{
		PrefabFile prefab;

		protected override object Load()
		{
			var choices = new List<DecalDefinition>();
			Material first = null;
			foreach ( var option in group.Items( "m_vecOptions" ).OfType<KV>() )
			{
				var path = content.FindDependency( option.GetValueOrDefault( "m_hMaterial" ) as string, ResourceType.Material );
				if ( path is null || GameResource.Load<DecalDefinition>( $"{path}/impact.decal" ) is not { ColorTexture: not null } decal ) continue;
				first ??= Material.Load( path );

				// CS2's weights are small integer ticket counts. Decal picks uniformly from the list.
				var weight = Math.Clamp( Convert.ToInt32( option.GetValueOrDefault( "m_flProbability" ) ?? 1 ), 0, 64 );
				for ( int i = 0; i < weight; i++ ) choices.Add( decal );
			}
			if ( choices.Count == 0 ) return null;

			var builder = new PrefabBuilder().WithName( Path );
			using ( builder.Scope() )
			{
				var root = new GameObject( false, Name );
				root.AddComponent<TemporaryEffect>();
				var mark = root.AddComponent<Decal>();
				mark.Decals = choices;
				mark.Depth = first.Attributes.GetFloat( "DecalDepth", mark.Depth );
				mark.Transient = true;
				root.Enabled = true;
			}
			return prefab = builder.Create();
		}

		protected override void Shutdown()
		{
			if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
			prefab = null;
		}
	}
}
