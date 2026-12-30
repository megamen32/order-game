//! Pure launch selection for the existing protocol-2 room service.
//!
//! The operator must explicitly select the pod profile and supply its own
//! specific private pod IPv4 through the existing deployment. No default
//! external bind, alternate route, protocol, player listener or store is
//! enabled here. The default local profile preserves the existing behavior.
use std::net::{Ipv4Addr, SocketAddr};

const ROOM_PORT: u16 = 8080;
const HOST: &str = "order.bezrabotnyi.com";

pub(crate) fn approved_room_host(host: &str) -> bool {
    host == HOST || host == "order.bezrabotnyi.com:443"
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ProfileError {
    ConflictingProductionArguments,
    MissingPodIp,
    InvalidPodIp,
    InvalidProbeHost,
    ExplicitMemoryStoreRequired,
    PrivateLocalStoreInProduction,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct LaunchProfile {
    room_bind: SocketAddr,
    strict_pod: bool,
    local_player: bool,
}

impl LaunchProfile {
    pub fn select(
        args: &[String],
        operator_pod_ip: Option<&str>,
        probe_host: Option<&str>,
        production_store: Option<&str>,
        private_local_store_requested: bool,
    ) -> Result<Self, ProfileError> {
        if !args.iter().any(|arg| arg == "--production-pod") {
            return Ok(Self {
                room_bind: (Ipv4Addr::LOCALHOST, ROOM_PORT).into(),
                strict_pod: false,
                local_player: args.iter().any(|arg| arg == "--local-player"),
            });
        }
        // The existing private SDK mode is never part of the production
        // profile, nor do we accept a second profile or unknown argument.
        if args.len() != 1 {
            return Err(ProfileError::ConflictingProductionArguments);
        }
        let ip: Ipv4Addr = operator_pod_ip
            .ok_or(ProfileError::MissingPodIp)?
            .parse()
            .map_err(|_| ProfileError::InvalidPodIp)?;
        // Require an explicit private IPv4. No wildcard, loopback, DNS name,
        // non-private address or configurable port.
        if !ip.is_private() {
            return Err(ProfileError::InvalidPodIp);
        }
        if !probe_host.is_some_and(approved_room_host) {
            return Err(ProfileError::InvalidProbeHost);
        }
        // The current production Python authority is in-memory. Durable Rust
        // store setup is separately operator-owned, not an implicit migration.
        if production_store != Some("memory") {
            return Err(ProfileError::ExplicitMemoryStoreRequired);
        }
        if private_local_store_requested {
            return Err(ProfileError::PrivateLocalStoreInProduction);
        }
        Ok(Self {
            room_bind: (ip, ROOM_PORT).into(),
            strict_pod: true,
            local_player: false,
        })
    }

    pub fn room_bind(self) -> SocketAddr {
        self.room_bind
    }

    pub fn strict_pod(self) -> bool {
        self.strict_pod
    }

    pub fn local_player(self) -> bool {
        self.local_player
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn production(
        args: &[&str],
        ip: Option<&str>,
        host: Option<&str>,
        store: Option<&str>,
        local_store: bool,
    ) -> Result<LaunchProfile, ProfileError> {
        let args = args.iter().map(|arg| (*arg).to_owned()).collect::<Vec<_>>();
        LaunchProfile::select(&args, ip, host, store, local_store)
    }

    fn valid() -> LaunchProfile {
        production(
            &["--production-pod"],
            Some("10.255.255.254"),
            Some(HOST),
            Some("memory"),
            false,
        )
        .unwrap()
    }

    #[test]
    fn local_profiles_preserve_loopback_and_optional_player() {
        for args in [vec![], vec!["--local-player"]] {
            // Production configuration alone never activates pod mode.
            let profile = production(
                &args,
                Some("10.255.255.254"),
                Some(HOST),
                Some("memory"),
                true,
            )
            .unwrap();
            assert_eq!(profile.room_bind(), "127.0.0.1:8080".parse().unwrap());
            assert!(!profile.strict_pod());
            assert_eq!(profile.local_player(), !args.is_empty());
        }
    }

    #[test]
    fn explicit_production_is_strict_one_private_http_listener() {
        let profile = valid();
        assert_eq!(profile.room_bind(), "10.255.255.254:8080".parse().unwrap());
        assert!(profile.strict_pod());
        assert!(!profile.local_player());
    }

    #[test]
    fn invalid_or_missing_operator_ip_refuses_before_bind() {
        for ip in [
            None,
            Some("0.0.0.0"),
            Some("127.0.0.1"),
            Some("192.0.2.1"),
            Some("255.255.255.255"),
            Some("::1"),
            Some("::ffff:10.1.1.1"),
            Some("10.0.0.1:8080"),
            Some("10.0.0.1:0"),
            Some("example.invalid"),
        ] {
            let expected = if ip.is_none() {
                ProfileError::MissingPodIp
            } else {
                ProfileError::InvalidPodIp
            };
            assert_eq!(
                production(&["--production-pod"], ip, Some(HOST), Some("memory"), false),
                Err(expected)
            );
        }
    }

    #[test]
    fn production_refuses_optional_player_unknown_or_duplicate_mode() {
        for args in [
            vec!["--production-pod", "--local-player"],
            vec!["--local-player", "--production-pod"],
            vec!["--production-pod", "--production-pod"],
            vec!["--production-pod", "--unknown"],
        ] {
            assert_eq!(
                production(
                    &args,
                    Some("10.255.255.254"),
                    Some(HOST),
                    Some("memory"),
                    false
                ),
                Err(ProfileError::ConflictingProductionArguments)
            );
        }
    }

    #[test]
    fn probe_host_uses_exact_existing_strict_host_allowlist() {
        for host in [
            None,
            Some("10.255.255.254:8080"),
            Some("order.bezrabotnyi.com:8080"),
            Some("example.invalid"),
        ] {
            assert_eq!(
                production(
                    &["--production-pod"],
                    Some("10.255.255.254"),
                    host,
                    Some("memory"),
                    false
                ),
                Err(ProfileError::InvalidProbeHost)
            );
        }
        assert!(approved_room_host(HOST));
        assert!(approved_room_host("order.bezrabotnyi.com:443"));
        assert!(!approved_room_host("order.bezrabotnyi.com:8080"));
    }

    #[test]
    fn production_store_must_explicitly_match_existing_memory_mode() {
        for store in [None, Some(""), Some("durable"), Some("local")] {
            assert_eq!(
                production(
                    &["--production-pod"],
                    Some("10.255.255.254"),
                    Some(HOST),
                    store,
                    false
                ),
                Err(ProfileError::ExplicitMemoryStoreRequired)
            );
        }
        assert_eq!(
            production(
                &["--production-pod"],
                Some("10.255.255.254"),
                Some(HOST),
                Some("memory"),
                true
            ),
            Err(ProfileError::PrivateLocalStoreInProduction)
        );
    }
}
