//! Limveld sortie template lock.
//!
//! Forces every Nightreign sortie to use one standard, non-special-terrain
//! Limveld map pattern (patternId 196, `[Libra]`, rareMap=0).  No config
//! files are read: the chosen pattern is compiled in and the game code is
//! patched statically at well-known RVAs after PE/version and exact-byte
//! verification (fail-closed).

#![allow(non_snake_case)]

use std::ffi::c_void;
use std::fs::OpenOptions;
use std::io::Write;
use std::path::PathBuf;
use std::ptr::{self, null, null_mut};
use std::sync::atomic::{AtomicPtr, Ordering};
use std::sync::{Mutex, OnceLock};
use std::time::{SystemTime, UNIX_EPOCH};

use windows_sys::core::BOOL;
use windows_sys::Win32::Foundation::{HINSTANCE, HMODULE, TRUE};
use windows_sys::Win32::System::Diagnostics::Debug::FlushInstructionCache;
use windows_sys::Win32::System::LibraryLoader::{GetModuleFileNameW, GetModuleHandleW};
use windows_sys::Win32::System::Memory::{VirtualProtect, PAGE_EXECUTE_READWRITE};
use windows_sys::Win32::System::Threading::{CreateThread, GetCurrentProcess};

const DLL_PROCESS_ATTACH: u32 = 1;
const DLL_PROCESS_DETACH: u32 = 0;

const PATTERN_ID: u32 = 196;

// Game build 1.3.3.0 (nightreign.exe).
const EXPECTED_TIMESTAMP: u32 = 0x69e0dc2a;
const EXPECTED_SIZE_OF_IMAGE: u32 = 0x07c5d600;

// 1) Map-pattern selection function (around RVA 0x6AEE40) picks a pattern
//    into r12d, then stores state+0xb48 and calls 0x6BB760 (early map layout
//    builder).  Force r12d=196 on both the normal fall-through and the null
//    fallback so the whole downstream map setup derives from pattern 196.
//    0x6AEE86: je 0x6AEEDF (74 57) -> je 0x6AEEDD (74 55)
//    0x6AEEDD: jmp +6; mov r12d,-1 (eb 06 41 bc ff ff ff ff)
//              -> mov r12d,196; nop; nop
const PATCH_SELECT_JCC_RVA: usize = 0x6AEE86;
const PATCH_SELECT_JCC_ORIG: [u8; 2] = [0x74, 0x57];
const PATCH_SELECT_JCC_NEW: [u8; 2] = [0x74, 0x55];

const PATCH_SELECT_R12_RVA: usize = 0x6AEEDD;
const PATCH_SELECT_R12_ORIG: [u8; 8] = [0xeb, 0x06, 0x41, 0xbc, 0xff, 0xff, 0xff, 0xff];
// mov r12d,196 ; nop ; nop
const PATCH_SELECT_R12_NEW: [u8; 8] = [0x41, 0xbc, 0xc4, 0x00, 0x00, 0x00, 0x90, 0x90];

// 2) SetupMapPatternInfo (RVA 0x6B06F0) reads state+0xb48 (the pre-selected
//    pattern) into r14d and derives rare-map event flags, patternSetId and
//    tile processors from it.  Force r14d=196 at entry so that path also
//    uses pattern 196 (no rare-map 7601..7606 flag, patternSetId=0).
//    0x6B07D5: mov r14d,[rax+0xb48] (44 8b b0 48 0b 00 00)
//              -> mov r14d,196 ; nop
const PATCH_SETUP_PATTERN_RVA: usize = 0x6B07D5;
const PATCH_SETUP_PATTERN_ORIG: [u8; 7] = [0x44, 0x8b, 0xb0, 0x48, 0x0b, 0x00, 0x00];
// mov r14d,196 ; nop
const PATCH_SETUP_PATTERN_NEW: [u8; 7] = [0x41, 0xbe, 0xc4, 0x00, 0x00, 0x00, 0x90];

static MODULE_ADDR: AtomicPtr<c_void> = AtomicPtr::new(null_mut());
static LOG_PATH: OnceLock<PathBuf> = OnceLock::new();
static LOG_LOCK: Mutex<()> = Mutex::new(());

fn timestamp() -> String {
    match SystemTime::now().duration_since(UNIX_EPOCH) {
        Ok(d) => format!("{}.{:03}", d.as_secs(), d.subsec_millis()),
        Err(_) => "0.000".to_string(),
    }
}

fn log(message: impl AsRef<str>) {
    let Some(path) = LOG_PATH.get() else {
        return;
    };
    let _guard = LOG_LOCK.lock().ok();
    if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(path) {
        let _ = writeln!(file, "{} {}", timestamp(), message.as_ref());
        let _ = file.flush();
    }
}

unsafe fn module_path(module: HMODULE) -> PathBuf {
    let mut buffer = [0u16; 32768];
    let len = GetModuleFileNameW(module, buffer.as_mut_ptr(), buffer.len() as u32);
    if len == 0 {
        return std::env::temp_dir().join("LimveldIsshinLock.dll");
    }
    PathBuf::from(String::from_utf16_lossy(&buffer[..len as usize]))
}

unsafe fn write_patch(addr: *mut u8, original: &[u8], replacement: &[u8]) -> bool {
    let len = original.len();
    if replacement.len() != len {
        log("patch: internal length mismatch");
        return false;
    }
    let mut old_protect: u32 = 0;
    if VirtualProtect(
        addr as *const c_void,
        len,
        PAGE_EXECUTE_READWRITE,
        &mut old_protect,
    ) == 0
    {
        log(format!("patch: VirtualProtect failed at {addr:p}"));
        return false;
    }
    ptr::copy_nonoverlapping(replacement.as_ptr(), addr, len);
    FlushInstructionCache(GetCurrentProcess(), addr as *const c_void, len);
    let mut ignored: u32 = 0;
    VirtualProtect(addr as *const c_void, len, old_protect, &mut ignored);
    let mut readback = vec![0u8; len];
    ptr::copy_nonoverlapping(addr as *const u8, readback.as_mut_ptr(), len);
    if readback != replacement {
        log(format!("patch: readback mismatch at {addr:p}"));
        return false;
    }
    true
}

unsafe fn apply_patches() -> bool {
    let module = GetModuleHandleW(null());
    if module.is_null() {
        log("patch: GetModuleHandleW(NULL) returned null");
        return false;
    }
    let base = module as *const u8;
    let e_lfanew = ptr::read_unaligned(base.add(0x3c) as *const u32) as usize;
    if e_lfanew == 0 || e_lfanew > 0x1000 {
        log(format!("patch: invalid e_lfanew 0x{e_lfanew:x}"));
        return false;
    }
    let pe = base.add(e_lfanew);
    let signature = ptr::read_unaligned(pe as *const u32);
    if signature != 0x0000_4550 {
        log(format!("patch: bad PE signature 0x{signature:08x}"));
        return false;
    }
    let timestamp = ptr::read_unaligned(pe.add(8) as *const u32);
    let size_of_image = ptr::read_unaligned(pe.add(24 + 56) as *const u32);
    log(format!(
        "patch: base={base:p} timestamp=0x{timestamp:08x} size_of_image=0x{size_of_image:x}"
    ));
    if timestamp != EXPECTED_TIMESTAMP || size_of_image != EXPECTED_SIZE_OF_IMAGE {
        log(format!(
            "patch: version mismatch (expected timestamp=0x{EXPECTED_TIMESTAMP:08x} size=0x{EXPECTED_SIZE_OF_IMAGE:x}); fail-closed"
        ));
        return false;
    }

    let sites: [(*mut u8, &[u8], &[u8], usize); 3] = [
        (
            base.add(PATCH_SELECT_JCC_RVA) as *mut u8,
            &PATCH_SELECT_JCC_ORIG,
            &PATCH_SELECT_JCC_NEW,
            PATCH_SELECT_JCC_RVA,
        ),
        (
            base.add(PATCH_SELECT_R12_RVA) as *mut u8,
            &PATCH_SELECT_R12_ORIG,
            &PATCH_SELECT_R12_NEW,
            PATCH_SELECT_R12_RVA,
        ),
        (
            base.add(PATCH_SETUP_PATTERN_RVA) as *mut u8,
            &PATCH_SETUP_PATTERN_ORIG,
            &PATCH_SETUP_PATTERN_NEW,
            PATCH_SETUP_PATTERN_RVA,
        ),
    ];

    // Verify every original site before modifying anything (fail-closed).
    for (addr, orig, _new, rva) in sites {
        let cur = std::slice::from_raw_parts(addr, orig.len());
        if cur != orig {
            log(format!(
                "patch: site 0x{rva:x} bytes mismatch: {:02x?}; fail-closed",
                cur
            ));
            return false;
        }
    }
    for (addr, orig, new, rva) in sites {
        if !write_patch(addr, orig, new) {
            log(format!("patch: write failed at RVA 0x{rva:x}"));
            return false;
        }
    }
    log(format!(
        "patch: applied pattern={PATTERN_ID} at RVA 0x{PATCH_SELECT_JCC_RVA:x}, 0x{PATCH_SELECT_R12_RVA:x}, 0x{PATCH_SETUP_PATTERN_RVA:x}"
    ));

    true
}

unsafe extern "system" fn init_thread(param: *mut c_void) -> u32 {
    let module = if param.is_null() {
        MODULE_ADDR.load(Ordering::SeqCst) as HMODULE
    } else {
        param as HMODULE
    };
    let dll = if module.is_null() {
        PathBuf::new()
    } else {
        module_path(module)
    };
    let dir = dll
        .parent()
        .map(|p| p.to_path_buf())
        .unwrap_or_else(|| std::env::temp_dir());
    let _ = LOG_PATH.set(dir.join("LimveldIsshinLock.log"));
    log(format!("limveld-isshin-lock: module={} test=night2 build=0.1.2", dll.display()));
    apply_patches();
    0
}

#[no_mangle]
pub unsafe extern "system" fn DllMain(
    instance: HINSTANCE,
    reason: u32,
    reserved: *mut c_void,
) -> BOOL {
    match reason {
        DLL_PROCESS_ATTACH => {
            MODULE_ADDR.store(instance, Ordering::SeqCst);
            let _ = CreateThread(null(), 0, Some(init_thread), instance, 0, null_mut());
        }
        DLL_PROCESS_DETACH => {
            if reserved.is_null() {
                log("limveld-isshin-lock: unloaded");
            } else {
                log("limveld-isshin-lock: process termination");
            }
        }
        _ => {}
    }
    TRUE
}

#[no_mangle]
pub extern "C" fn LimveldIsshinLockVersion() -> u32 {
    PATTERN_ID
}
