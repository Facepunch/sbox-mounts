using System;

namespace Source1;

partial class MapLoader
{
	private sealed class AmbientSoundLoader : EntityLoader
	{
		public override bool SupportsSkybox => false;
		public override void Load( EntityBuilder builder, MapEntity entity ) => builder.BuildAmbientSound( entity );
	}

	private sealed partial class EntityBuilder
	{
		public void BuildAmbientSound( MapEntity entity )
		{
			if ( entity.Get( "message" ) is not { Length: > 0 } message ) return;
			var flags = entity.Integer( "spawnflags" );
			var go = new GameObject( World, false, entity.Get( "targetname", "ambient_generic" ) );
			go.LocalPosition = entity.Vector( "origin" );
			var sound = go.AddComponent<MapAmbientSound>();
			sound.Mount = owner.Host.Ident;
			sound.ContentRoot = owner.ContentRoot;
			sound.Message = message;
			sound.Volume = Math.Clamp( entity.Number( "health", 10 ) / 10, 0, 1 );
			var pitch = entity.Integer( "pitch" );
			sound.Pitch = pitch > 0 ? Math.Min( pitch, 255 ) / 100f : 1;
			sound.Radius = (flags & 1) != 0 ? 0 : entity.Number( "radius" );
			sound.StartSilent = (flags & 16) != 0;
			sound.OneShot = (flags & 32) != 0;
			TrackParent( entity, go );
			RegisterEntityIO( entity, sound );
			go.Enabled = true;
		}
	}
}
