using Sandbox.Animation;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	// Several animation sets can import the same notify object from another package.
	sealed class NotifySource( string path, UnrealPackage package, UnrealPackage.Export export )
	{
		bool loaded;
		AnimationEvent payload;

		public AnimationEvent Load( GameMount host, Stream local )
		{
			if ( loaded ) return payload;
			using var external = local is null ? host.files.OpenRead( path ) : null;
			using var reader = new ExportReader( local ?? external, package, export );
			var type = package.ClassName( export );
			if ( type is "AnimNotify_Effect" or "AnimNotify_DestroyEffect" )
			{
				payload = ReadEffect( reader, type, host.UnitsToInches );
				loaded = true;
				return payload;
			}
			var sample = type is "AnimNotify_Sound" or "CustomSoundNotify" or "KFWeaponSoundNotify" ? new AnimationSound() : null;
			while ( reader.ReadTag( out var tag ) )
			{
				switch ( tag.Name )
				{
					case "EventName":
						var target = reader.ReadObjectName();
						if ( target != "None" ) payload = new AnimationTrigger { EventName = target };
						break;
					case "NotifyName":
						var name = reader.ReadObjectName();
						if ( name != "None" ) payload = new AnimationNotify { Name = name };
						break;
					case "Sound" when sample is not null:
						int id = reader.ReadIndex();
						if ( id != 0 ) sample.Sample = host.AssetUri( package, "sounds", package.ObjectPath( id, Path.GetFileNameWithoutExtension( path ) ), "vsnd" );
						break;
					case "Volume" when sample is not null: sample.Volume = reader.ReadSingle(); break;
					case "Radius" when sample is not null: sample.Radius = reader.ReadInt32() * host.UnitsToInches; break;
				}
				reader.BaseStream.Position = tag.End;
			}
			if ( sample?.Sample is not null )
			{
				// A SoundGroup holds no audio of its own: keep the samples it picks from.
				if ( host.GetByPath( sample.Sample ) is null && host.SoundGroupSamples( sample.Sample[$"mount://{host.Ident}/".Length..] ) is { Length: > 0 } members )
					sample.Samples = System.Array.ConvertAll( members, m => $"mount://{host.Ident}/{m}.vsnd" );
				payload = sample;
			}
			loaded = true;
			return payload;
		}

		AnimationEvent ReadEffect( ExportReader reader, string type, float units )
		{
			if ( type == "AnimNotify_DestroyEffect" )
			{
				var stop = new AnimationDestroyEffect();
				while ( reader.ReadTag( out var field ) )
				{
					if ( field.Name == "DestroyTag" ) stop.Tag = reader.ReadObjectName();
					if ( field.Name == "bExpireParticles" ) stop.ExpireParticles = field.BoolValue;
					reader.BaseStream.Position = field.End;
				}
				return stop;
			}

			var effect = new AnimationEffect();
			while ( reader.ReadTag( out var field ) )
			{
				switch ( field.Name )
				{
					case "EffectClass":
						int id = reader.ReadIndex();
						if ( id != 0 ) effect.EffectClass = package.ObjectPath( id, Path.GetFileNameWithoutExtension( path ) );
						break;
					case "Bone": effect.Bone = reader.ReadObjectName(); break;
					case "Attach": effect.Attach = field.BoolValue; break;
					case "Tag": effect.Tag = reader.ReadObjectName(); break;
					case "DrawScale": effect.Scale = reader.ReadSingle(); break;
					case "OffsetLocation":
						var v = reader.ReadVector();
						effect.Offset = v.WithY( -v.y ) * units;
						break;
				}
				reader.BaseStream.Position = field.End;
			}
			return effect.EffectClass is null ? null : effect;
		}
	}
}
