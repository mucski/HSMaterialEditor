Exporter regression test (Unity 5.3.5f1). Copy this folder to <project>\Assets\ShaderPackKitTest (with ShaderPackKit
also in Assets), then run:
  Unity.exe -batchmode -nographics -quit -projectPath <project> -executeMethod HS1ExporterSelfTest.RefusesBrokenShader
Exit code 0 = the exporter refused the broken shader. Remove the folder afterwards (the broken shader logs errors).
