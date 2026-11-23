"""Run offline checks in the same embedded Mono runtime shipped with this game.

No Unity player, scene or save is started. Unity's default interface methods are
unsupported by the Windows CLR, and its bundled Harmony targets Mono rather than
CoreCLR, so those runtimes cannot verify the actual native patch signatures.
"""
import ctypes
import os
import pathlib
import sys

root = pathlib.Path(__file__).resolve().parents[3]
managed = root / 'Probably Stolen_Data' / 'Managed'
runtime = root / 'MonoBleedingEdge' / 'EmbedRuntime'
os.add_dll_directory(str(runtime))
mono = ctypes.CDLL(str(runtime / 'mono-2.0-bdwgc.dll'))
mono.mono_set_assemblies_path.argtypes = [ctypes.c_char_p]
mono.mono_set_assemblies_path(os.fsencode(managed))
mono.mono_set_dirs.argtypes = [ctypes.c_char_p, ctypes.c_char_p]
mono.mono_set_dirs(os.fsencode(managed), os.fsencode(root / 'MonoBleedingEdge' / 'etc'))
mono.mono_config_parse.argtypes = [ctypes.c_char_p]
mono.mono_config_parse(None)
mono.mono_jit_init_version.argtypes = [ctypes.c_char_p, ctypes.c_char_p]
mono.mono_jit_init_version.restype = ctypes.c_void_p
domain = mono.mono_jit_init_version(b'SmartStash.OfflineTests', b'v4.0.30319')
if not domain:
    raise RuntimeError('Failed to initialize the bundled Mono runtime')
binary = pathlib.Path(sys.argv[1]).resolve()
mono.mono_domain_assembly_open.argtypes = [ctypes.c_void_p, ctypes.c_char_p]
mono.mono_domain_assembly_open.restype = ctypes.c_void_p
assembly = mono.mono_domain_assembly_open(domain, os.fsencode(binary))
if not assembly:
    raise RuntimeError('Failed to load offline tests')
mono.mono_jit_exec.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int, ctypes.POINTER(ctypes.c_char_p)]
mono.mono_jit_exec.restype = ctypes.c_int
args = (ctypes.c_char_p * 2)(os.fsencode(binary), os.fsencode(managed))
result = mono.mono_jit_exec(domain, assembly, 2, args)
# Python exits the isolated process; no Unity player cleanup or save callbacks.
sys.exit(result)
