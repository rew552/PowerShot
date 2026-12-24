using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using PowerShot.Models;

namespace PowerShot.Utils
{
    internal static class RecycleBin
    {
        private const uint FOF_SILENT = 0x0004;
        private const uint FOF_NOCONFIRMATION = 0x0010;
        private const uint FOF_NOERRORUI = 0x0400;
        private const uint FOF_NO_CONNECTED_ELEMENTS = 0x2000;
        private const uint FOF_WANTNUKEWARNING = 0x4000;
        private const uint FOFX_RECYCLEONDELETE = 0x00080000;
        private const uint FOFX_EARLYFAILURE = 0x00100000;

        public static void Move(IList<ExplorerItem> items, IntPtr owner)
        {
            var type = Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"));
            var operation = (IFileOperation)Activator.CreateInstance(type);
            try
            {
                var guard = new RecycleGuard();
                operation.SetOwnerWindow(owner);
                operation.SetOperationFlags(FOFX_RECYCLEONDELETE | FOF_WANTNUKEWARNING | FOF_NO_CONNECTED_ELEMENTS |
                    FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOFX_EARLYFAILURE);

                var shellItemId = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
                foreach (var item in items)
                {
                    IntPtr shellItem;
                    SHCreateItemFromParsingName(item.FullPath, IntPtr.Zero, ref shellItemId, out shellItem);
                    try { operation.DeleteItem(shellItem, guard); }
                    finally { Marshal.Release(shellItem); }
                }

                int result = operation.PerformOperations();
                bool aborted;
                operation.GetAnyOperationsAborted(out aborted);
                if (guard.Refused) throw new IOException("ごみ箱を利用できない項目があるため、処理を中止しました。");
                Marshal.ThrowExceptionForHR(result);
                if (aborted || guard.RecycledCount != items.Count)
                    throw new IOException("すべての項目の移動を確認できませんでした。一覧をご確認ください。");
            }
            finally { Marshal.ReleaseComObject(operation); }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IntPtr item);

        // Keep unused slots in the native IFileOperation vtable in order.
        [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation
        {
            void Advise(IntPtr sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOperationFlags(uint flags);
            void SetProgressMessage(IntPtr message);
            void SetProgressDialog(IntPtr dialog);
            void SetProperties(IntPtr changes);
            void SetOwnerWindow(IntPtr hwnd);
            void ApplyPropertiesToItem(IntPtr item);
            void ApplyPropertiesToItems(IntPtr items);
            void RenameItem(IntPtr item, IntPtr name, IntPtr sink);
            void RenameItems(IntPtr items, IntPtr name);
            void MoveItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
            void MoveItems(IntPtr items, IntPtr folder);
            void CopyItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
            void CopyItems(IntPtr items, IntPtr folder);
            void DeleteItem(IntPtr item, [MarshalAs(UnmanagedType.Interface)] IFileOperationProgressSink sink);
            void DeleteItems(IntPtr items);
            void NewItem(IntPtr folder, uint attributes, IntPtr name, IntPtr template, IntPtr sink);
            [PreserveSig] int PerformOperations();
            void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }
    }

    [ComVisible(true), Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink
    {
        void StartOperations();
        void FinishOperations(int result);
        void PreRenameItem(uint flags, IntPtr item, IntPtr name);
        void PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr renamed);
        void PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        void PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr moved);
        void PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        void PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr copied);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycled);
        void PreNewItem(uint flags, IntPtr folder, IntPtr name);
        void PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created);
        void UpdateProgress(uint total, uint completed);
        void ResetTimer();
        void PauseTimer();
        void ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class RecycleGuard : IFileOperationProgressSink
    {
        private const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x80;
        private const int E_ABORT = unchecked((int)0x80004004);

        public bool Refused { get; private set; }
        public int RecycledCount { get; private set; }

        // Veto a permanent delete before the shell can perform it, including any fallback attempt.
        public int PreDeleteItem(uint flags, IntPtr item)
        {
            if ((flags & TSF_DELETE_RECYCLE_IF_POSSIBLE) != 0) return 0;
            Refused = true;
            return E_ABORT;
        }

        public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycled)
        {
            if (result < 0) return result;
            if (recycled == IntPtr.Zero) return E_ABORT;
            RecycledCount++;
            return 0;
        }

        public void StartOperations() { }
        public void FinishOperations(int result) { }
        public void PreRenameItem(uint flags, IntPtr item, IntPtr name) { }
        public void PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr renamed) { }
        public void PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { }
        public void PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr moved) { }
        public void PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { }
        public void PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr copied) { }
        public void PreNewItem(uint flags, IntPtr folder, IntPtr name) { }
        public void PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created) { }
        public void UpdateProgress(uint total, uint completed) { }
        public void ResetTimer() { }
        public void PauseTimer() { }
        public void ResumeTimer() { }
    }
}
