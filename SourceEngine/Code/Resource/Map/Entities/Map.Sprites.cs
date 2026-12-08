using System;

namespace Source1;

partial class MapLoader
{
	private sealed class SpriteEntityLoader : EntityLoader
	{
		public override void Load( EntityBuilder builder, MapEntity entity ) => builder.BuildSprite( entity );
	}

	private sealed partial class EntityBuilder
	{
		public void BuildSprite( MapEntity entity )
		{
			var model = entity.Get( "model" );
			if ( string.IsNullOrWhiteSpace( model ) ) return;
			var material = VmtFile.NormalizePath( System.IO.Path.ChangeExtension( model, ".vmt" ), ".vmt" );
			var resource = owner.Host.GetContentPath( material, owner.ContentRoot );
			if ( resource is null ) return;
			var name = entity.Get( "targetname" );
			var go = new GameObject( World, false, string.IsNullOrEmpty( name ) ? "env_sprite" : name );
			go.LocalPosition = entity.Vector( "origin" );
			var sprite = go.AddComponent<MapSprite>();
			sprite.Mount = owner.Host.Ident;
			sprite.MaterialPath = resource[($"mount://{owner.Host.Ident}/").Length..];
			sprite.ContentRoot = owner.ContentRoot;
			sprite.Scale = entity.Number( "scale", 1 );
			sprite.RenderMode = entity.Integer( "rendermode" );
			sprite.NoDissipation = entity.Integer( "renderfx" ) == 14;
			var tint = entity.Vector( "rendercolor", new Vector3( 255 ) ) / 255f;
			sprite.Tint = new Color( tint.x, tint.y, tint.z, entity.Number( "renderamt", 255 ) / 255f );
			sprite.StartOn = string.IsNullOrEmpty( name ) || (entity.Integer( "spawnflags" ) & 1) != 0;
			RegisterEntityIO( entity, sprite );
			go.Enabled = true;
		}
	}
}
