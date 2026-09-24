# Granny Bink texture decoding

The adapted MIT sources, exact revision, and distributed license are listed in
`THIRD-PARTY-NOTICES.md` under Granny Bink texture decoder. The implementation
retains signed 16-bit coefficient wrapping and uses bounded input spans,
allocation admission, and cancellation. `Gr2Bink1RangeDecoder` and
`Gr2Bink1ArithmeticModel` are independent 0BSD implementations based on local
runtime observations; they are not copies of the MIT entropy implementation.

This codec decodes texture mips, not BIK video. Game runtime DLLs remain
developer-only differential references and are never loaded by this codec.
