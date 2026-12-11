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
# HopperHelper initializes decorative color swatches during a placement query.
# Supply only that cosmetic engine call; all inventory/shape logic remains native.
@ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_void_p)
def test_color_parser(_text, color):
    ctypes.memset(color, 0, 4)
    return 0

mono.mono_add_internal_call.argtypes = [ctypes.c_char_p, ctypes.c_void_p]
mono.mono_add_internal_call(b'UnityEngine.ColorUtility::DoTryParseHtmlColor', ctypes.cast(test_color_parser, ctypes.c_void_p))
# No localization assets or Unity logger are initialized in the offline host.
@ctypes.CFUNCTYPE(None, ctypes.c_int, ctypes.c_int, ctypes.c_void_p, ctypes.c_void_p)
def test_debug_log(_log_type, _log_option, _message, _context):
    pass

mono.mono_add_internal_call(b'UnityEngine.DebugLogHandler::Internal_Log', ctypes.cast(test_debug_log, ctypes.c_void_p))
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
