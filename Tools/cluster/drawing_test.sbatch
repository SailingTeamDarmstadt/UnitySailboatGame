#!/bin/bash
# Drawing test on one GPU (docs/LINUX.md). From the folder that holds this file and Linux/:
#     sbatch drawing_test.sbatch                            one RTX 6000
#     sbatch --gres=gpu:h100:1 drawing_test.sbatch          another card (a100, v100)
#     sbatch -A <project> drawing_test.sbatch               another project than your default one
#SBATCH --job-name=sailsim-draw
#SBATCH --ntasks=1
#SBATCH --cpus-per-task=16
#SBATCH --mem-per-cpu=3G
#SBATCH --time=00:30:00
#SBATCH --gres=gpu:rtx6000:1
#SBATCH --output=drawing-test-%j.txt

cd "${SLURM_SUBMIT_DIR:-.}" || exit 1
python3 drawing_test.py --sim Linux/SailSim.x86_64 --out "results-${SLURM_JOB_ID:-local}" "$@"
code=$?
tar -czf "results-${SLURM_JOB_ID:-local}.tar.gz" "results-${SLURM_JOB_ID:-local}"
echo "Send back: $PWD/results-${SLURM_JOB_ID:-local}.tar.gz"
exit $code
