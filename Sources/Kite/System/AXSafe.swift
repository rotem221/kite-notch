import ApplicationServices

/// Apps answer Accessibility with whatever they like: read a value only
/// when it really is of the expected type (a wrong one would crash Kitte).
nonisolated func axGet<T>(_ value: CFTypeRef?, _ type: AXValueType, _ out: inout T) -> Bool {
    guard let value, CFGetTypeID(value) == AXValueGetTypeID(),
          AXValueGetType(value as! AXValue) == type else { return false }
    return AXValueGetValue(value as! AXValue, type, &out)
}

nonisolated func axElement(_ value: CFTypeRef?) -> AXUIElement? {
    guard let value, CFGetTypeID(value) == AXUIElementGetTypeID() else { return nil }
    return (value as! AXUIElement)
}
