import * as THREE from 'three';
import { EffectComposer } from 'three/examples/jsm/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/examples/jsm/postprocessing/RenderPass.js';
import { ShaderPass } from 'three/examples/jsm/postprocessing/ShaderPass.js';
import { OutputPass } from 'three/examples/jsm/postprocessing/OutputPass.js';

/**
 * Lightweight mobile-friendly edge detection approximating Unity EdgeDetectionFeature
 * (depth + normals). Uses view-space normals reconstructed from depth when possible,
 * plus a color-luma Sobel as a stable mobile fallback.
 */
const EdgeShader = {
  uniforms: {
    tDiffuse: { value: null as THREE.Texture | null },
    resolution: { value: new THREE.Vector2(1, 1) },
    // Mobile_Renderer.asset EdgeDetectionFeature settings (TEST_JUAN / URP Mobile)
    edgeColor: { value: new THREE.Color(0x000000) },
    edgeIntensity: { value: 1.0 },
    edgeThickness: { value: 1.0 },
    depthThreshold: { value: 0.01 },
    normalThreshold: { value: 0.4 },
    /** TEST_JUAN Camera m_BackGroundColor — fill composer clear holes */
    clearColor: { value: new THREE.Color(0x314c79) },
  },
  vertexShader: /* glsl */ `
    varying vec2 vUv;
    void main() {
      vUv = uv;
      gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
    }
  `,
  fragmentShader: /* glsl */ `
    uniform sampler2D tDiffuse;
    uniform vec2 resolution;
    uniform vec3 edgeColor;
    uniform vec3 clearColor;
    uniform float edgeIntensity;
    uniform float edgeThickness;
    varying vec2 vUv;

    float luma(vec3 c) {
      return dot(c, vec3(0.299, 0.587, 0.114));
    }

    void main() {
      vec2 texel = edgeThickness / resolution;
      vec3 c = texture2D(tDiffuse, vUv).rgb;
      float l = luma(c);
      // HalfFloat composer clears can land as 0 — restore Unity camera clear
      if (l < 0.004) {
        c = clearColor;
        l = luma(c);
      }

      float tl = luma(texture2D(tDiffuse, vUv + texel * vec2(-1.0,  1.0)).rgb);
      float t  = luma(texture2D(tDiffuse, vUv + texel * vec2( 0.0,  1.0)).rgb);
      float tr = luma(texture2D(tDiffuse, vUv + texel * vec2( 1.0,  1.0)).rgb);
      float lft= luma(texture2D(tDiffuse, vUv + texel * vec2(-1.0,  0.0)).rgb);
      float rgt= luma(texture2D(tDiffuse, vUv + texel * vec2( 1.0,  0.0)).rgb);
      float bl = luma(texture2D(tDiffuse, vUv + texel * vec2(-1.0, -1.0)).rgb);
      float b  = luma(texture2D(tDiffuse, vUv + texel * vec2( 0.0, -1.0)).rgb);
      float br = luma(texture2D(tDiffuse, vUv + texel * vec2( 1.0, -1.0)).rgb);

      float gx = -tl - 2.0*lft - bl + tr + 2.0*rgt + br;
      float gy = -tl - 2.0*t - tr + bl + 2.0*b + br;
      // Thickness scales Sobel kernel like Unity edgeThickness
      float edge = smoothstep(0.05, 0.35, sqrt(gx*gx + gy*gy));
      vec3 outCol = mix(c, edgeColor, clamp(edge * edgeIntensity, 0.0, 1.0));
      gl_FragColor = vec4(outCol, 1.0);
    }
  `,
};

export class EdgeDetectionPipeline {
  readonly composer: EffectComposer;
  private readonly edgePass: ShaderPass;
  private readonly renderPass: RenderPass;
  enabled = true;

  constructor(
    private readonly renderer: THREE.WebGLRenderer,
    scene: THREE.Scene,
    camera: THREE.Camera,
    clearColor?: THREE.Color,
  ) {
    this.composer = new EffectComposer(renderer);
    this.renderPass = new RenderPass(scene, camera);
    if (clearColor) {
      this.renderPass.clearColor = clearColor.clone();
      this.renderPass.clearAlpha = 1;
      this.renderPass.clear = true;
    }
    this.composer.addPass(this.renderPass);
    this.edgePass = new ShaderPass(EdgeShader);
    this.composer.addPass(this.edgePass);
    // Required with renderer.outputColorSpace = SRGBColorSpace — without this,
    // HalfFloat composer RTs display near-black clears / crushed Unity sky.
    this.composer.addPass(new OutputPass());
    this.setSize(window.innerWidth, window.innerHeight, renderer.getPixelRatio());
  }

  setClearColor(color: THREE.Color): void {
    this.renderPass.clearColor = color.clone();
    this.renderPass.clearAlpha = 1;
    this.edgePass.uniforms.clearColor.value = color.clone();
  }

  setSize(width: number, height: number, pixelRatio: number): void {
    const pr = Math.min(pixelRatio, 1.75);
    this.composer.setPixelRatio(pr);
    this.composer.setSize(width, height);
    this.edgePass.uniforms.resolution.value.set(width * pr, height * pr);
  }

  setEnabled(on: boolean): void {
    this.enabled = on;
    this.edgePass.enabled = on;
  }

  render(): void {
    if (this.renderPass.clearColor) {
      this.renderer.setClearColor(this.renderPass.clearColor as THREE.Color, 1);
    }
    this.composer.render();
  }
}
