#!/usr/bin/env bash
# Builds the small ffmpeg.exe that TABTAK's video window runs (LGPL-2.1-or-later build: no GPL or non-free parts).
# It only receives and decodes: network streams in, pictures out on a pipe. No encoder but BMP, no file access.
#   tools/video/build-ffmpeg.sh <ffmpeg-source.tar.xz> <out-dir> [win64|linux]
# Source: the unmodified release tarball from ffmpeg.org (also in Ubuntu's archive as ffmpeg_<version>.orig.tar.xz).
# The LGPL asks that whoever gets ffmpeg.exe can get its source: publish the same tarball with the release.
# The source is unpacked and built in <out-dir>/build-<target>, which is left there and must not exist yet.
# Needs: gcc-mingw-w64-x86-64 (win64), make, nasm.
set -euo pipefail
SRC="$(readlink -f "$1")"; OUT="$(mkdir -p "$2" && cd "$2" && pwd)"; TARGET="${3:-win64}"
WORK="$OUT/build-$TARGET"
mkdir "$WORK"
tar -xf "$SRC" -C "$WORK" --strip-components=1
cd "$WORK"
ARGS=(--disable-everything --disable-autodetect --disable-doc --disable-debug --disable-ffplay --disable-ffprobe
      --disable-avdevice --enable-network
      --enable-protocol=tcp,udp,rtp,srtp,tls,http,https,crypto,rtmp,rtmps,pipe
      --enable-demuxer=rtsp,rtp,sdp,mpegts,flv,live_flv,hls,mov,matroska,h264,hevc,mjpeg,mpjpeg
      --enable-decoder=h264,hevc,mpeg2video,mpeg4,mjpeg,vp8,vp9
      --enable-parser=h264,hevc,mpegvideo,mpeg4video,mjpeg,vp8,vp9,aac
      --enable-bsf=h264_mp4toannexb,hevc_mp4toannexb,extract_extradata,vp9_superframe_split
      --enable-encoder=bmp --enable-muxer=image2pipe
      --enable-filter=scale,fps,format,null)
EXE=ffmpeg
if [ "$TARGET" = win64 ]; then
  EXE=ffmpeg.exe
  ARGS+=(--arch=x86_64 --target-os=mingw32 --cross-prefix=x86_64-w64-mingw32- --enable-schannel --enable-w32threads
         --extra-ldflags="-static -Wl,--dynamicbase,--nxcompat,--high-entropy-va")
fi
./configure "${ARGS[@]}" >"$OUT/configure-$TARGET.log" 2>&1 || { tail -20 "$OUT/configure-$TARGET.log"; tail -20 ffbuild/config.log; exit 1; }
grep '^License:' "$OUT/configure-$TARGET.log" | tee "$OUT/license-$TARGET.txt"
grep -q '^License: LGPL version 2.1 or later' "$OUT/license-$TARGET.txt" || { echo "FAIL  not an LGPL build"; exit 1; }
make -j"$(nproc)" "$EXE" >"$OUT/make-$TARGET.log" 2>&1 || { tail -30 "$OUT/make-$TARGET.log"; exit 1; }
cp "$EXE" "$OUT/$EXE"; cp COPYING.LGPLv2.1 "$OUT/ffmpeg-LICENSE.txt"
echo "OK $OUT/$EXE ($(stat -c %s "$OUT/$EXE") bytes)"
