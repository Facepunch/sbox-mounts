using System.Globalization;

namespace Source1;

partial class MapLoader
{
	private class PropEntityLoader( bool animated = false ) : EntityLoader
	{
		public override void Load( EntityBuilder builder, MapEntity entity )
		{
			var instance = builder.BuildProp( Read( entity ), entity, animated );
			if ( !instance.IsValid() ) return;
			var wantsDamage = entity.Get( "OnTakeDamage" ) is not null;
			Component damage = null;
			if ( (wantsDamage || entity.Get( "OnBreak" ) is not null) && instance.GetComponent<Prop>( true ).IsValid() )
				damage = instance.GetOrAddComponent<PropDamage>();
			else if ( wantsDamage && instance.GetComponent<Component.IDamageable>( true ) is null )
			{
				instance.AddComponent<PropDamageOutput>();
				damage = instance.GetComponent<ModelRenderer>( true );
			}

			var target = Configure( entity, instance ) ?? damage;
			if ( !target.IsValid() && entity.Get( "OnAwakened" ) is not null )
				target = (Component)instance.GetComponent<Prop>( true ) ?? instance.GetComponent<Rigidbody>( true );
			if ( !target.IsValid() && entity.Get( "targetname" ) is { Length: > 0 } )
				target = (Component)instance.GetComponent<Prop>( true ) ?? instance.GetComponent<ModelRenderer>( true );
			if ( target.IsValid() ) builder.RegisterEntityIO( entity, target );
		}

		protected virtual Component Configure( MapEntity entity, GameObject instance ) => null;
		protected virtual MapProp Read( MapEntity entity ) => ReadProp( entity );
	}

	private class DynamicPropEntityLoader() : PropEntityLoader( true )
	{
		protected override Component Configure( MapEntity entity, GameObject instance )
		{
			var model = instance.GetComponent<Prop>( true )?.Model ?? instance.GetComponent<ModelRenderer>( true )?.Model;
			if ( !model.IsValid() ) return null;
			var hidden = entity.Integer( "StartDisabled" ) != 0;
			if ( !hidden && model.MaterialGroupCount < 2 && ModelClips.Of( model ).Count == 0 ) return null;
			var initial = InitialSequence( entity, model );
			if ( string.IsNullOrEmpty( initial ) && string.IsNullOrEmpty( entity.Get( "targetname" ) ) ) return null;
			if ( instance.NetworkMode != NetworkMode.Object ) MakeNetworkRoot( instance );
			var animation = instance.AddComponent<PropAnimation>();
			animation.Hidden = hidden;
			animation.Sequence = initial;
			animation.DefaultSequence = entity.Get( "DefaultAnim" );
			animation.HoldAnimation = entity.Integer( "HoldAnimation" ) != 0;
			return animation;
		}

		protected virtual string InitialSequence( MapEntity entity, Model model ) => entity.Get( "DefaultAnim" );

		protected override MapProp Read( MapEntity entity )
		{
			var prop = base.Read( entity );
			var parented = entity.Get( "parentname" ) is { Length: > 0 };
			return prop with
			{
				Visible = prop.Visible && entity.Integer( "StartDisabled" ) == 0,
				Physics = parented ? PropPhysics.Kinematic : prop.Physics,
				Gameplay = !parented
			};
		}
	}

	private sealed class KinematicPropLoader( string model ) : PropEntityLoader
	{
		protected override MapProp Read( MapEntity entity ) => base.Read( entity ) with
		{
			Model = model, Physics = PropPhysics.Kinematic
		};
	}

	private sealed class FurnitureEntityLoader : DynamicPropEntityLoader
	{
		protected override string InitialSequence( MapEntity entity, Model model ) => ModelSequences.Of( model ).All.FirstOrDefault()?.Name;

		// Scripted furniture has no solid root. Maps can supply separate blocking brushes.
		protected override MapProp Read( MapEntity entity ) => base.Read( entity ) with { Solid = 0 };
	}

	private sealed class PhysicsPropEntityLoader( System.Func<MapEntity, GameObject, Component> configure = null ) : PropEntityLoader
	{
		protected override Component Configure( MapEntity entity, GameObject instance ) => configure?.Invoke( entity, instance );

		protected override MapProp Read( MapEntity entity )
		{
			var flags = entity.Integer( "spawnflags" );
			return base.Read( entity ) with
			{
				Physics = PropPhysics.Rigid,
				Gameplay = true,
				StartAsleep = (flags & 1) != 0,
				EnableOnPhyscannon = (flags & 64) != 0,
				MotionEnabled = (flags & 8) == 0 && entity.Integer( "damagetoenablemotion" ) <= 0 && entity.Number( "forcetoenablemotion" ) <= 0,
				MassScale = entity.Number( "massscale", 1 )
			};
		}
	}

	private sealed class RagdollEntityLoader : PropEntityLoader
	{
		protected override Component Configure( MapEntity entity, GameObject instance )
		{
			if ( entity.Integer( "StartDisabled" ) != 0 ) instance.Enabled = false;
			return instance.GetComponent<ModelPhysics>( true );
		}

		protected override MapProp Read( MapEntity entity ) => base.Read( entity ) with
		{
			Physics = PropPhysics.Ragdoll,
			MotionEnabled = (entity.Integer( "spawnflags" ) & 0x4000) == 0,
			StartAsleep = (entity.Integer( "spawnflags" ) & 0x10000) != 0,
			RagdollPose = entity.Get( "angleOverride" )
		};
	}

	private static float ReadModelScale( MapEntity entity )
	{
		var text = entity.Get( "modelscale" );
		if ( text is null ) return 1;

		// Some maps use a decimal comma here, which ends the numeric prefix read by MapEntity.Number.
		if ( float.TryParse( text.Replace( ',', '.' ), NumberStyles.Float, CultureInfo.InvariantCulture, out var scale )
			&& float.IsFinite( scale ) && scale > 0 )
			return scale;

		Log.Warning( $"Prop '{entity.Get( "targetname" ) ?? entity.Get( "model" )}' has invalid modelscale '{text}'. Using 1." );
		return 1;
	}

	private static MapProp ReadProp( MapEntity entity )
	{
		var className = entity.Get( "classname" );
		var color = entity.Vector( "rendercolor", new Vector3( 255 ) ) / 255.0f;
		var renderMode = entity.Integer( "rendermode" );
		var alpha = renderMode == 0 ? 1 : entity.Number( "renderamt", 255 ) / 255.0f;
		return new MapProp( entity.Get( "model" ), entity.Get( "targetname" ) ?? className.ToLowerInvariant(), entity.Vector( "origin" ), ReadEntityAngles( entity ), ReadModelScale( entity ), entity.Integer( "skin" ), entity.Integer( "solid", 6 ), new Color( color.x, color.y, color.z, alpha ), Visible: renderMode != 10 );
	}
}
