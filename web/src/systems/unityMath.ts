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
  // Mirror through XY (negate Z axis): qx,qy,qz,qw → -qx, -qy, qz, qw is wrong;
  // correct for LH→RH with Z flip: (-x, y, -z, w).
  return out.set(-x, y, -z, w).normalize();
}

export function applyUnityTransform(
  obj: THREE.Object3D,
  position: [number, number, number],
  rotation: [number, number, number, number],
  scale: [number, number, number],
): void {
  unityToThreePosition(position[0], position[1], position[2], obj.position);
  unityToThreeQuaternion(rotation[0], rotation[1], rotation[2], rotation[3], obj.quaternion);
  // Mirror Z scale to keep determinant positive under Z-flip of basis.
  obj.scale.set(scale[0], scale[1], scale[2]);
}
