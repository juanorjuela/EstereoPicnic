import * as THREE from 'three';

/**
 * Unity (left-handed, Y-up) → Three.js (right-handed, Y-up).
 * Mesh FBXs are re-exported via Blender with Unity axis_forward=-Z / axis_up=Y
 * so geometry already matches Unity's FBX import orientation; only scene
 * transforms from YAML need handedness conversion.
 */
export function unityToThreePosition(
  x: number,
  y: number,
  z: number,
  out = new THREE.Vector3(),
): THREE.Vector3 {
  return out.set(x, y, -z);
}

export function unityToThreeQuaternion(
  x: number,
  y: number,
  z: number,
  w: number,
  out = new THREE.Quaternion(),
): THREE.Quaternion {
  /**
   * Props are Assimp Z-up meshes (same as the Unity FBX source). Unity prefab
   * quaternions already include the FBX importer’s −90° X when needed, so we
   * apply them as authored. With position Z-flip only, using (x,y,z,w) as-is
   * matches TEST_JUAN island compositions better than LH→RH quat negation
   * (which double-flipped Blender-baked Y-up meshes).
   */
  return out.set(x, y, z, w).normalize();
}

export function applyUnityTransform(
  obj: THREE.Object3D,
  position: [number, number, number],
  rotation: [number, number, number, number],
  scale: [number, number, number],
): void {
  unityToThreePosition(position[0], position[1], position[2], obj.position);
  unityToThreeQuaternion(rotation[0], rotation[1], rotation[2], rotation[3], obj.quaternion);
  obj.scale.set(scale[0], scale[1], scale[2]);
}
