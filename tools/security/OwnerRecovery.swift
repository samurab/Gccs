// Build locally with swiftc. Only the public key and single-use signature leave this Mac.
import CryptoKit
import Foundation
import LocalAuthentication
import Security

func stop(_ message: String) -> Never {
    FileHandle.standardError.write(Data((message + "\n").utf8))
    exit(1)
}

let args = CommandLine.arguments
guard args.count == 3, ["enroll", "public", "sign"].contains(args[1]),
      ["staging", "production"].contains(args[2]) else {
    stop("Usage: OwnerRecovery enroll|public|sign staging|production")
}
let environment = args[2]
let context = LAContext()
guard SecureEnclave.isAvailable, context.canEvaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, error: nil),
      context.biometryType == .touchID else { stop("Touch ID and Secure Enclave are required.") }
context.localizedFallbackTitle = ""
let label = "FeDril Owner recovery " + environment
let item: [String: Any] = [
    kSecClass as String: kSecClassGenericPassword,
    kSecAttrAccount as String: "OwnerRecovery-v1",
    kSecAttrService as String: label
]
var query = item
query[kSecReturnData as String] = true
var stored: CFTypeRef?
let status = SecItemCopyMatching(query as CFDictionary, &stored)
typealias DeviceKey = SecureEnclave.P256.Signing.PrivateKey
do {
    let key: DeviceKey
    if args[1] == "enroll" {
        guard status == errSecItemNotFound else { stop("Key already exists or Keychain is unavailable.") }
        guard let acl = SecAccessControlCreateWithFlags(nil, kSecAttrAccessibleWhenUnlockedThisDeviceOnly,
            [.privateKeyUsage, .biometryCurrentSet], nil) else { stop("Unable to enforce biometric access.") }
        key = try DeviceKey(accessControl: acl, authenticationContext: context)
        var create = item
        create[kSecValueData as String] = key.dataRepresentation
        create[kSecAttrLabel as String] = label
        create[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        guard SecItemAdd(create as CFDictionary, nil) == errSecSuccess else { stop("Keychain storage failed.") }
    } else {
        guard status == errSecSuccess, let data = stored as? Data else { stop("Key unavailable.") }
        key = try DeviceKey(dataRepresentation: data, authenticationContext: context)
    }
    if args[1] == "sign" {
        print("Enter the approved case ID from your change record, then the signing challenge on a new line.")
        guard let expected = readLine(), let challenge = readLine() else { stop("No challenge.") }
        let fields = challenge.components(separatedBy: "|")
        guard fields.count == 10, fields[0] == "FeDril-Owner-v1", fields[1] == expected.lowercased(),
              fields[1...7].allSatisfy({ UUID(uuidString: $0)?.uuidString.lowercased() == $0 }),
              fields[8...9].allSatisfy({ $0.count == 64 && $0.allSatisfy({ $0.isHexDigit }) }) else {
            stop("Invalid or unexpected case.")
        }
        print("Verify \(environment) workspace \(fields[2]), Owner \(fields[5]), customer \(fields[7]).")
        print("Type APPROVE only if these match the separately verified plan.")
        guard readLine() == "APPROVE" else { stop("Cancelled.") }
        context.localizedReason = "Approve FeDril \(environment) Owner recovery for case \(fields[1])"
        let signature = try key.signature(for: Data(challenge.utf8))
        print(signature.rawRepresentation.base64EncodedString())
    } else {
        print(key.publicKey.derRepresentation.base64EncodedString())
    }
} catch { stop("Secure Enclave operation failed or was cancelled.") }
