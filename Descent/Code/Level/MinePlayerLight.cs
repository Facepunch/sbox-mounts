using System;

namespace Descent;

public sealed partial class DescentLevel
{
	sealed partial class LightView
	{
		SceneLight _weaponLight;
		float _ambient;
		Color _tint;
		// One room and its six possible exits. Reuse the same shadowless lights
		// for every model, independent of the number of props and players.
		readonly ScenePointLight[] _rooms = new ScenePointLight[7];
		readonly int[] _roomIds = new int[7];
		Transform _roomTransform;

		// PlayerFlashlight lives in the game assembly. Only recognize its own
		// enabled spot, never unrelated spotlights or the companion fill light.
		static bool IsFlashlight( SpotLight beam )
		{
			if ( !beam.GetComponentInParent<PlayerController>().IsValid() ) return false;
			foreach ( var component in beam.Components.GetAll() )
				if ( component.Active && component.GetType().Name == "PlayerFlashlight" ) return true;
			return false;
		}

		void ClearWeaponLight()
		{
			if ( _weaponLight.IsValid() ) _weaponLight.Delete();
			_weaponLight = null;
		}

		internal void ClearModelLights()
		{
			if ( _objectsLit ) ResetObjectLights();
			ClearWeaponLight();
			for ( int i = 0; i < _rooms.Length; i++ )
			{
				if ( _rooms[i].IsValid() ) _rooms[i].Delete();
				_rooms[i] = null;
			}
		}

		// PIGGY.C stores avg_color in each bitmap header. Resolve only the
		// current frame and palette index, without touching decoded pixels.
		Color Tint( int segment )
		{
			var owner = GameMount.Current;
			var palette = owner.Palette;
			var rgb = Vector3.Zero;
			for ( int side = 0; side < 6; side++ )
			{
				var face = _mine.GetSide( segment, side );
				if ( face.Corners.IsEmpty || (face.Child >= 0 && _level.Walls.CanFly( segment, side )) ) continue;
				var (baseId, overlay) = _level.Textures( face );
				float weight = 0;
				foreach ( var uv in face.Corners.Span ) weight += uv.Light;
				for ( int layer = 0; layer < (overlay == 0 ? 1 : 2); layer++ )
				{
					int bitmap = _level._materials.Bitmap( layer == 0 ? baseId : overlay & 16383 );
					if ( (uint)bitmap >= owner.Pig.Bitmaps.Count ) continue;
					var b = owner.Pig.Bitmaps[bitmap];
					if ( b.AverageColor >= 254 ) continue;
					var color = palette[b.AverageColor];
					rgb += new Vector3( color.r, color.g, color.b ) * ((b.Flags & 4) != 0 ? 4 : weight);
				}
			}
			float peak = Math.Max( rgb.x, Math.Max( rgb.y, rgb.z ) );
			return peak > 0 ? new Color( rgb.x / peak, rgb.y / peak, rgb.z / peak ) : Color.White;
		}

		float Dynamic( int segment )
		{
			int sum = 0;
			foreach ( int v in _mine.Segments.Span[segment].Vertices.Span ) sum += (int)_light[v];
			return (sum >> 3) / 65536f;
		}

		void UpdateModelLights( int count )
		{
			var tint = Tint( _start );
			float dynamicLight = Dynamic( _start );
			UpdateWeaponLight( tint, dynamicLight );
			var transform = _level.WorldTransform;
			bool moved = transform != _roomTransform;
			_roomTransform = transform;
			if ( moved ) Array.Fill( _roomIds, -1 );
			int used = 0;
			for ( int i = 0; i < count && i < _rooms.Length; i++ )
			{
				int s = _list[i];
				if ( i > 0 && _segDepth[i] != 0 ) break;
				var room = _rooms[used];
				var segment = _mine.Segments.Span[s];
				if ( !room.IsValid() || _roomIds[used] != s )
				{
					if ( !room.IsValid() )
						_rooms[used] = room = new ScenePointLight( _level.Scene.SceneWorld )
						{
							ShadowsEnabled = false,
							FogLighting = SceneLight.FogLightingMode.None
						};
					_roomIds[used] = s;
					var center = _mine.Center( s );
					float extent = 0;
					foreach ( int v in segment.Vertices.Span )
						extent = MathF.Max( extent, (_mine.Points.Span[v] - center).Position.LengthSquared );
					float radius = MathF.Max( 1, MathF.Sqrt( extent ) );
					room.Position = transform.PointToWorld( center.Position + Vector3.Up * (radius / 2) );
					room.Radius = radius * 1.5f;
					room.QuadraticAttenuation = 10000f / (radius * radius);
				}
				used++;
				float brightness = segment.Light + (i == 0 ? dynamicLight : Dynamic( s ));
				var color = (i == 0 ? tint : Tint( s )) * Math.Clamp( brightness, 0, 1 );
				if ( room.LightColor != color ) room.LightColor = color;
				if ( !room.RenderingEnabled ) room.RenderingEnabled = true;
			}
			for ( int i = used; i < _rooms.Length; i++ )
				if ( _rooms[i].IsValid() && _rooms[i].RenderingEnabled ) _rooms[i].RenderingEnabled = false;
		}

		// LIGHTING.C compute_object_light: slew the static component by four
		// units per second. The dynamic term is the mean of the eight corners.
		void UpdateWeaponLight( Color tint, float dynamicLight )
		{
			foreach ( var player in _level.Scene.GetAllComponents<PlayerController>() )
			{
				if ( player.IsProxy || !player.Active ||
					player.GetComponent<BaseInventoryComponent>()?.ActiveItem is not BaseCombatWeapon item ||
					!item.IsValid() || !item.ViewModel.IsValid() || !item.ViewModel.Active ) continue;
				var camera = _level.Scene.Camera;
				var eye = camera.View;
				var segment = _mine.Segments.Span[_start];
				if ( !_weaponLight.IsValid() )
				{
					_ambient = segment.Light;
					_tint = tint;
					_weaponLight = new ScenePointLight( _level.Scene.SceneWorld, eye.Position, 128, Color.White )
					{
						RenderLayer = SceneRenderLayer.ViewModel,
						ShadowsEnabled = false,
						FogLighting = SceneLight.FogLightingMode.None
					};
				}
				float step = 4 * Time.Delta;
				_ambient += Math.Clamp( segment.Light - _ambient, -step, step );
				_tint = Color.Lerp( _tint, tint, Math.Clamp( step, 0, 1 ) );
				// The viewer is at distance zero: half beam * (1/4 + 1/2).
				float brightness = Math.Clamp( _ambient + 0.375f + dynamicLight, 0, 1 );
				_weaponLight.Position = eye.Position + eye.Rotation.Up * 24;
				_weaponLight.LightColor = _tint * brightness;
				return;
			}
			ClearWeaponLight();
		}
	}
}
